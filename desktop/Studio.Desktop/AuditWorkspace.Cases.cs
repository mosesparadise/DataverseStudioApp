using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Studio.Audit;
using Studio.Dataverse;
using Studio.Identity;

namespace Studio.Desktop;

internal sealed partial class AuditWorkspace
{
    private sealed record LocalCase(Guid Id,string Name,string Notes,Guid[] EventIds,DateTimeOffset Created,
        DateTimeOffset NoteUntil,DateTimeOffset? SnapshotUntil,Dictionary<Guid,string[]>? Snapshot,
        AuditQuery? Query,CompareSpec? Compare,string? Field);
    private sealed record Vault(int Schema,AuditSettings Settings,List<LocalCase> Items);
    private sealed record Preview(Guid[] Events,string Format,string Profile,DateTimeOffset Until);
    private sealed record Snapshot(Guid AuditId,string[] Fields);
    private sealed record SharedCase(Guid CaseId,int Version,bool Owner,DateTimeOffset Created,
        Guid[] AuditIds,string? Annotation,bool Archive,Snapshot[] Snapshots);
    private sealed record SharedCases(SharedCase[] Items);
    private Preview? preview;
    private SharedCase[]? shared;
    private object[] Cases() => vault.Items.Select(item => (object)new
    {
        item.Id,item.Name,item.SnapshotUntil,
        eventIds = opened == item.Id ? item.EventIds : [],
        notes = opened == item.Id && item.NoteUntil > DateTimeOffset.UtcNow ? item.Notes : ""
    }).ToArray();
    private Vault vault = new(1,AuditSettings.Default,[]);
    private Guid? opened;
    private Guid? openShared;
    // Only CompareSpec goes to disk. Keep the approved projection separate from later, unpinned comparisons.
    private sealed record ComparisonPin(CompareSpec Plan, Comparison[] Fields, bool Rechecked);
    private ComparisonPin? pinnedComparison;
    private object? ProjectPin() => !privacy && pinnedComparison is {} pin ? new
    {
        pin.Plan.Mode, pin.Plan.RecordedOnly, pin.Plan.ChangedOnly, pin.Fields, pin.Rechecked,
        eventIds = pin.Plan.RequiredEvents()
    } : null;
    private object? restoredQuery, restoredComparison, sharedEvidence;
    private static readonly object FileGate = new();

    private byte[] Binding()
    {
        var env = Live.Target.Environment;
        var key = $"v1|{env.TenantId}|{env.OrganizationId}|{env.ResourceOrigin.Host}|{Live.Target.UserId}|{Live.Application}|{human}|{route?.Assigned}|{route?.Api}";
        return SHA256.HashData(Encoding.UTF8.GetBytes("Studio.Audit|" + key));
    }

    private void LoadStore() => UpdateStore(null,default);

    private void UpdateStore(Func<Vault,Vault>? update,CancellationToken ct)
    {
        if (directory == null)
        {
            if (update != null) throw new DesktopError("Protected local storage is unavailable.");
            return;
        }
        lock (FileGate)
        {
            var binding = Binding();
            var key = Convert.ToHexString(binding);
            var path = Path.Combine(directory,key + ".bin");
            using var mutex = new Mutex(false,"Local\\Studio.Audit." + key);
            try { if (!mutex.WaitOne(2000)) throw new DesktopError("The local case store is busy. Try again."); }
            catch (AbandonedMutexException) { }
            try
            {
                var value = new Vault(1,AuditSettings.Default,[]);
                if (File.Exists(path))
                {
                    if (new FileInfo(path).Length > 8_388_608) throw new InvalidDataException();
                    var plain = ProtectedData.Unprotect(File.ReadAllBytes(path),binding,DataProtectionScope.CurrentUser);
                    try { value = JsonSerializer.Deserialize<Vault>(plain) ?? throw new InvalidDataException(); }
                    finally { CryptographicOperations.ZeroMemory(plain); }
                    if (value.Schema != 1 || value.Items.Count > 100) throw new InvalidDataException();
                }
                var now = DateTimeOffset.UtcNow;
                var dirty = false;
                for (var i = 0;i < value.Items.Count;i++)
                {
                    var item = value.Items[i];
                    var expiry = item.Created.AddDays(policy?.SnapshotDays ?? 7);
                    var noteExpiry = item.Created.AddDays(policy?.NoteDays ?? 30);
                    if (item.SnapshotUntil > expiry) item = item with { SnapshotUntil = expiry };
                    if (item.NoteUntil > noteExpiry) item = item with { NoteUntil = noteExpiry };
                    if (item.SnapshotUntil <= now) item = item with { Snapshot = null, SnapshotUntil = null };
                    if (item.NoteUntil <= now) item = item with { Notes = "" };
                    dirty |= value.Items[i] != item;
                    value.Items[i] = item;
                }
                if (update != null) value = update(value);
                if (dirty || update != null)
                {
                    var plain = JsonSerializer.SerializeToUtf8Bytes(value);
                    byte[] encrypted;
                    try { encrypted = ProtectedData.Protect(plain,binding,DataProtectionScope.CurrentUser); }
                    finally { CryptographicOperations.ZeroMemory(plain); }
                    if (encrypted.Length > 8_388_608) throw new DesktopError("The case store is full.");
                    Directory.CreateDirectory(directory);
                    var stage = path + "." + Guid.NewGuid().ToString("N");
                    try
                    {
                        using (var stream = new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            stream.Write(encrypted);
                            stream.Flush(true);
                        }
                        ct.ThrowIfCancellationRequested();
                        File.Move(stage,path,true);
                    }
                    finally { File.Delete(stage); }
                }
                if (settings.AutoTrace != value.Settings.AutoTrace || settings.Reveal != value.Settings.Reveal ||
                    !settings.Hidden.SequenceEqual(value.Settings.Hidden) || !settings.Visible.SequenceEqual(value.Settings.Visible))
                    Reset();
                vault = value;
                settings = value.Settings;
                if (opened.HasValue && !value.Items.Any(item => item.Id == opened && item.Snapshot != null))
                    sharedEvidence = null;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or
                                          CryptographicException or JsonException)
            {
                throw new DesktopError("Studio could not verify the protected audit store. Check Windows storage access.");
            }
            finally { mutex.ReleaseMutex(); }
        }
    }

    private Guid[] Pinned(JsonElement body)
    {
        var ids = body.GetProperty("eventIds").EnumerateArray().Select(e => Event(e.GetGuid()).AuditId).Distinct().ToArray();
        if (ids.Length is 0 or > 20) throw Invalid();
        return ids;
    }

    private async Task<Evidence[]> RecheckAsync(Guid[] ids,bool includeDetail,CancellationToken ct)
    {
        var result = new List<Evidence>();
        tables.Clear();
        foreach (var id in ids)
        {
            var original = candidates[id];
            AuditEvent row;
            try { row = await RefreshAsync(id,ct); }
            catch (DataverseException ex) when (Missing(ex)) { DiscardComparisons(original); throw; }
            if (row != original) { DiscardComparisons(original); throw Invalid(); }
            var safe = includeDetail ? await ReadDetailAsync(row,ct) : null;
            if (includeDetail && safe == null) throw new DesktopError("Evidence changed. Check access and preview again.");
            result.Add(new(row,safe));
        }
        return result.ToArray();
    }

    private async Task ReopenAsync(Guid[] ids,LocalCase? item,CancellationToken ct)
    {
        Reset();
        foreach (var id in ids)
        {
            try
            {
                var row = await RefreshAsync(id,ct);
                candidates.Add(id,row); matches.Add(id);
                if (item?.Snapshot?.ContainsKey(id) == true) await ReadDetailAsync(row,ct);
            }
            catch (DataverseException ex) when (Missing(ex)) { gaps.Add(id); }
        }
        if (item?.Compare is {} plan && candidates.TryGetValue(plan.Row,out var selectedRow))
        {
            var same = candidates.Values.Where(x => x.RecordId == selectedRow.RecordId && x.Table == selectedRow.Table)
                .OrderBy(x => x.CreatedOn).ToArray();
            await AnalyzeRecordAsync(selectedRow,same,plan,null,ct);
            pinnedComparison = new(plan,comparison!,Rechecked:true);
            restoredComparison = new
            {
                op = "compare",searchId,eventId = plan.Row,plan.Mode,plan.RecordedOnly,
                leftId = plan.Left.EventId,rightId = plan.Right?.EventId,
                beforeLeft = plan.Left.Before,beforeRight = plan.Right?.Before,
                from = plan.Left.At.UtcDateTime,to = plan.Right?.At.UtcDateTime
            };
        }
        if (item?.Query is {} query) restoredQuery = new
        {
            from = query.From.UtcDateTime,to = query.To.UtcDateTime,query.RecordId,query.Table,
            query.ActorId,query.Operation,item.Field
        };
        if (item?.Snapshot is {} data) sharedEvidence = new
        {
            archive = false, snapshots = data.Where(s => details.ContainsKey(s.Key) && !gaps.Contains(s.Key))
                .Select(s => new Snapshot(s.Key,s.Value)).ToArray()
        };
        opened = item?.Id;
        LoadStore();
        notice = gaps.Count > 0 ? "Some pinned evidence is unavailable. Missing sources and dependent copies are withheld."
            : "Reopened pinned events with current access. The surrounding history has not been loaded.";
    }

    private async Task CaseAsync(string op,JsonElement body,CancellationToken ct)
    {
        if (privacy) throw new DesktopError("Cases and reports are unavailable in Privacy mode.");
        Guid? id = body.TryGetProperty("caseId",out var property) ? property.GetGuid() : null;
        if (op is "shared" or "share" or "openShared" or "unshare")
        {
            await ShareAsync(op,id,body,ct);
            return;
        }
        var item = id != null ? vault.Items.SingleOrDefault(x => x.Id == id) ?? throw Invalid() : null;
        if (op == "reopen" && item != null) { await ReopenAsync(item.EventIds,item,ct); return; }
        if (op == "delete" && item != null)
        {
            UpdateStore(v => v with { Items = v.Items.Where(c => c.Id != id).ToList() },ct);
            if (opened == id) { opened = null; Reset(); }
            return;
        }
        if (op == "export") { await ExportAsync(ct); return; }
        var ids = Pinned(body);
        if (op == "preview")
        {
            var format = Text(body,"format");
            var profile = Text(body,"profile");
            if (format is not ("PDF" or "Excel" or "JSON" or "CSV") || profile is not ("standard" or "technical") ||
                policy != null && profile == "technical" && !policy.Sharing) throw Invalid();
            report = AuditReports.Preview(await RecheckAsync(ids,true,ct),format,profile);
            preview = new(ids,format,profile,DateTimeOffset.UtcNow.AddMinutes(5));
            return;
        }
        if (op != "save") throw Invalid();
        var name = Text(body,"name").Trim();
        var notes = Text(body,"notes");
        if (name.Length is 0 or > 80 || name.Any(char.IsControl) || notes.Length > 1000) throw Invalid();
        var copy = Flag(body,"snapshot");
        var plan = IncludedComparison(ids);
        var evidence = await RecheckAsync(ids,copy,ct);
        if (plan != IncludedComparison(ids))
            throw new DesktopError("The comparison evidence changed. Review and pin the comparison again before saving.");
        var created = item?.Created ?? DateTimeOffset.UtcNow;
        var saved = new LocalCase(item?.Id ?? Guid.NewGuid(),name,notes,ids,created,
            item?.NoteUntil ?? created.AddDays(policy?.NoteDays ?? 30),
            copy ? item?.SnapshotUntil ?? created.AddDays(policy?.SnapshotDays ?? 7) : null,
            copy ? evidence.ToDictionary(x => x.Event.AuditId,x => x.Detail!.Changes.Select(c => c.Field).ToArray()) : null,
            spec?.Query ?? item?.Query,plan,spec?.Field ?? item?.Field);
        if (policy != null && !await AuthorizeAsync("verify",ct)) throw Invalid();
        opened = saved.Id;
        UpdateStore(v =>
        {
            if (v.Items.Any(c => c.Id != id && c.Name == name) || id != null && !v.Items.Any(c => c.Id == id))
                throw new DesktopError("Choose a unique name or reopen the saved case.");
            var remaining = v.Items.Where(c => c.Id != id).ToList();
            if (remaining.Count >= 100) throw new DesktopError("The case limit has been reached.");
            remaining.Insert(0,saved);
            return v with { Items = remaining };
        },ct);
        notice = "Investigation saved for this identity on this device.";
    }

    private CompareSpec? IncludedComparison(Guid[] ids) =>
        pinnedComparison is {} pin && pin.Plan.RequiredEvents().All(ids.Contains) ? pin.Plan : null;

    private async Task CheckSharedAsync(Guid caseId,CancellationToken ct)
    {
        try
        {
            var allowed = await ManagedAsync<SharedCases>("cases",new { action = "open",caseId },ct);
            var current = allowed.Items.Single();
            if (current.CaseId != caseId) throw Invalid();
            if (sharedEvidence != null)
                sharedEvidence = new { current.Annotation,current.Snapshots,current.Archive };
        }
        catch { Reset(); throw; }
    }

    private async Task ExportAsync(CancellationToken ct)
    {
        var ticket = preview ?? throw Invalid();
        preview = null;
        var extension = ticket.Format == "Excel" ? "xlsx" : ticket.Format.ToLowerInvariant();
        var path = await SaveAs(owner,extension,ct);
        if (path == null) { notice = "Export cancelled."; return; }
        var evidence = await RecheckAsync(ticket.Events,true,ct);
        if (ticket.Until <= DateTimeOffset.UtcNow || AuditReports.Preview(evidence,ticket.Format,ticket.Profile) != report ||
            policy != null && !await AuthorizeAsync("verify",ct)) throw Invalid();
        var data = AuditReports.Render(evidence,ticket.Format,ticket.Profile);
        var stage = path + "." + Guid.NewGuid().ToString("N") + ".partial";
        try
        {
            await using (var output = new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                await output.WriteAsync(data,ct);
            ct.ThrowIfCancellationRequested();
            tab.CheckScope(tab.Scope);
            File.Move(stage,path,true);
        }
        finally { File.Delete(stage); }
        notice = "Masked report saved. Downloaded copies are outside Studio retention controls.";
    }

    private async Task ShareAsync(string op,Guid? id,JsonElement body,CancellationToken ct)
    {
        if (policy?.Sharing != true) throw Invalid();
        Task<SharedCases> Send(object args) => ManagedAsync<SharedCases>("cases",args,ct);
        if (op == "share")
        {
            var ids = Pinned(body);
            if (ids.Length > 10) throw new DesktopError("Select up to ten events to share.");
            var recipientId = body.GetProperty("recipientId").GetGuid();
            var annotation = Text(body,"annotation");
            if (recipientId == Guid.Empty || annotation is not ("review" or "verified" or "follow-up")) throw Invalid();
            foreach (var auditId in ids)
                if ((await ManagedAsync<AuditEvent>("byId",new { auditId },ct)) != candidates[auditId]) throw Invalid();
            var created = (await Send(new { action = "create",operationId = Guid.NewGuid(),auditIds = ids,
                annotation,snapshot = Flag(body,"snapshot"),archive = Flag(body,"archive") })).Items.Single();
            await Send(new { action = "share",operationId = Guid.NewGuid(),created.CaseId,created.Version,recipientId });
            notice = "Shared with the selected recipient. Private notes remain on this device.";
        }
        if (op == "openShared")
        {
            var result = (await Send(new { action = "open",caseId = id })).Items.Single();
            if (result.Version != body.GetProperty("version").GetInt32()) throw Invalid();
            await ReopenAsync(result.AuditIds,null,ct);
            openShared = result.CaseId;
            sharedEvidence = new { result.Annotation,result.Snapshots,result.Archive };
        }
        if (op == "unshare")
        {
            await Send(new { action = "delete",operationId = Guid.NewGuid(),caseId = id,version = body.GetProperty("version").GetInt32() });
            if (openShared == id) Reset();
        }
        shared = (await Send(new { action = "list" })).Items;
    }
}
