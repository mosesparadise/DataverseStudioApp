using System.Text.Json;
using Studio.Audit;
using Studio.Dataverse;
using Studio.Identity;

namespace Studio.Desktop;

internal sealed partial class AuditWorkspace
{
    private bool Hidden(string? table, string field) => privacy || table == null ||
        settings.Hidden.Contains($"{table}.{field}") || policy?.Fields.Any(r => r.Table == table && r.Field == field && r.Mask) == true;

    private bool Reviewed(string? table, string field) => policy == null
        ? settings.Visible.Contains($"{table}.{field}") : policy.Fields.Any(r => r.Table == table && r.Field == field && !r.Mask);

    private AuditValue? Safe(AuditTable? metadata, string field, AuditValue? value, bool reveal = false) =>
        AuditPrivacy.Filter(metadata,field,value,Hidden(metadata?.Table,field),Reviewed(metadata?.Table,field),reveal);

    private async Task<AuditTable?> MetadataAsync(string table, CancellationToken ct)
    {
        if (!AuditRequest.Logical(table)) throw Invalid();
        if (tables.TryGetValue(table,out var metadata)) return metadata;
        try
        {
            metadata = ServiceOnly ? await ManagedAsync<AuditTable>("metadata",new { table },ct) :
                await reader.AuditMetadataAsync(Live.Target,Live.Token,table,ct);
            if (metadata.Table != table) throw Invalid();
        }
        catch (DataverseException e) when (Missing(e)) { metadata = null; }
        tables[table] = metadata;
        return metadata;
    }

    private async Task<AuditDetail?> ReadDetailAsync(AuditEvent row, CancellationToken ct,
        IReadOnlySet<string>? approved = null)
    {
        try
        {
            var raw = ServiceOnly ? await ManagedAsync<AuditDetail>("detail",new { auditId = row.AuditId },ct) :
                await reader.AuditDetailAsync(Live.Target,Live.Token,row,ct);
            var meta = row.Table != null && raw.Changes.Count > 0 ? await MetadataAsync(row.Table,ct) : null;
            ct.ThrowIfCancellationRequested();
            AuditChange Project(AuditChange c, bool reveal)
            {
                AuditValue? Value(AuditValue? v) => Safe(meta,c.Field,v,reveal);
                return new(c.Field,Value(c.OldValue),Value(c.NewValue));
            }
            var safe = raw with { Changes = raw.Changes.Select(c => Project(c,false)).ToArray(),
                Links = privacy ? [] : raw.Links.Where(link => !Hidden(row.Table,link.Relationship)).ToArray() };
            if (details.TryGetValue(row.AuditId,out var prior) &&
                (prior.Partial != safe.Partial || !prior.Changes.SequenceEqual(safe.Changes)))
                DiscardComparisons(row);
            details[row.AuditId] = safe;
            if (safe.Partial) gaps.Add(row.AuditId); else gaps.Remove(row.AuditId);
            if (approved == null) return safe;
            // A fresh read may include different fields or newly restricted metadata.
            return safe with
            {
                Changes = safe.Changes.Select((c,i) => approved.Contains(c.Field) && IsMasked(c) && MayReveal(row.Table,c.Field)
                    ? Project(raw.Changes[i],true) : c).ToArray()
            };
        }
        catch (DataverseException e) when (Missing(e))
        {
            gaps.Add(row.AuditId);
            if (details.Remove(row.AuditId)) DiscardComparisons(row);
            notice = "The event is visible but its detail is unavailable. This is a gap in coverage.";
            return null;
        }
    }

    private static bool IsMasked(AuditChange c) => c.OldValue?.Kind == "masked" || c.NewValue?.Kind == "masked";

    private string RevealPolicy => policy == null ? settings.Reveal : policy.MicrosoftReveal;

    private bool MayReveal(string? table,string field) =>
        !ServiceOnly && table != null && !Hidden(table,field) && AuditPrivacy.Readable(tables.GetValueOrDefault(table),field) &&
        RevealPolicy is "field" or "session";

    private object ProjectDetail(AuditEvent row, AuditDetail? singleUse = null)
    {
        var cached = details.GetValueOrDefault(row.AuditId) ?? new AuditDetail("Unavailable",[]);
        var data = singleUse ?? cached;
        return new
        {
            eventId = Handle(row.AuditId), kind = data.Kind + (data.Partial ? " · incomplete" : ""),
            revealedCount = singleUse == null ? 0 : cached.Changes.Count(IsMasked) - data.Changes.Count(IsMasked),
            changes = data.Changes.Select(c =>
            {
                var masked = IsMasked(c);
                return new { c.Field, before = AuditEvidence.Point(c.OldValue,null).Text,
                    after = AuditEvidence.Point(c.NewValue,null).Text, masked,
                    canReveal = masked && MayReveal(row.Table,c.Field) };
            }).ToArray(),
            related = data.Links.Select(link => new { link.Table, id = link.RecordId,
                name = "Recorded relationship · " + link.Relationship }).ToArray()
        };
    }

    private bool sessionConsent;
    private async Task<AuditDetail?> RevealAsync(AuditEvent row, string? field, CancellationToken ct)
    {
        if (selected != row.AuditId || !details.TryGetValue(row.AuditId,out var cached)) throw Invalid();
        var fields = cached.Changes.Where(c => (field == null || c.Field == field) && IsMasked(c) && MayReveal(row.Table,c.Field))
            .Select(c => c.Field).ToHashSet(StringComparer.Ordinal);
        if (fields.Count == 0) throw Invalid();
        var session = RevealPolicy == "session";
        var host = Live.Target.Environment.ResourceOrigin.Host;
        const string cancelled = "Reveal cancelled. The values are still masked.";
        if (field != null)
        {
            if (!(session && sessionConsent) && !await Confirm(owner,
                $"Show original values for {row.Table}.{field} in {host}?" +
                (session ? "\nFurther field reveals in this investigation will not prompt until you mask." : ""),ct))
                throw new DesktopError(cancelled);
            sessionConsent = session;
        }
        else if (session)
        {
            // Bulk approval never grants access to a different field or event later.
            var label = fields.Count == 1 ? "field" : "fields";
            if (!await Confirm(owner,$"Show original values for {fields.Count} eligible {label} on this {row.Table} event in {host}?"+
                "\nThis approval applies only to this event. Check who can see your screen.",ct))
            {
                notice = cancelled;
                return null;
            }
        }
        else
        {
            var step = 0;
            foreach (var name in fields)
            {
                ct.ThrowIfCancellationRequested();
                if (await Confirm(owner,$"Show original values for {row.Table}.{name} in {host}?"+
                    $"\nField {++step} of {fields.Count}. Choosing No cancels the whole reveal.",ct)) continue;
                notice = cancelled;
                return null;
            }
        }

        // Approval can outlast a policy revision, a shared grant or a local setting change.
        ct.ThrowIfCancellationRequested();
        if (!await AuthorizeAsync("verify",ct)) return null;
        if (openShared is Guid sharedId) await CheckSharedAsync(sharedId,ct);
        LoadStore();
        if (selected != row.AuditId) throw Invalid();
        tables.Remove(row.Table!);
        return await ReadDetailAsync(row,ct,fields);
    }

    private async Task TracesAsync(AuditEvent row, CancellationToken ct)
    {
        traces = Array.Empty<object>();
        if (!Live.Target.TraceAccess || privacy || ServiceOnly || policy?.TraceLookup == "off" ||
            row.Table == null || row.IsTableAuditChange || row.Operation is < 1 or > 3)
        {
            notice = "Trace suggestions are unavailable for this event or connection.";
            return;
        }
        try
        {
            await reader.RevalidateAsync(Live.Target,Live.Token,ct);
            var result = await reader.SearchAsync(Live.Target,Live.Token,
                new(row.CreatedOn.AddMinutes(-2),row.CreatedOn.AddMinutes(2),Message:row.OperationLabel,Entity:row.Table),ct);
            traces = result.Rows.Where(t => t.CreatedAt != null || t.StartedAt != null)
                .Where(t => (row.CreatedOn-(t.CreatedAt ?? t.StartedAt)!.Value).Duration() <= TimeSpan.FromMinutes(2))
                .OrderBy(t => (row.CreatedOn-(t.CreatedAt ?? t.StartedAt)!.Value).Duration()).Take(10)
                .Select(t => new { t.Id, at = t.CreatedAt ?? t.StartedAt, name = t.TypeName ?? "Plug-in",
                    reason = "Possible match · same table and operation within two minutes. No confirmed record or transaction link." })
                .ToArray();
        }
        catch (DataverseException ex) when (Missing(ex)) { notice = "Trace metadata is unavailable. Audit access is unchanged."; }
    }

    // Older cases predate the display filter and show all rechecked fields.
    private sealed record CompareSpec(Guid Row, string Mode, Anchor Left, Anchor? Right, bool RecordedOnly,
        bool ChangedOnly = false)
    {
        public Guid[] RequiredEvents() => new Guid?[] { Row, Left.EventId, Right?.EventId }
            .OfType<Guid>().Distinct().ToArray();
    }
    private CompareSpec? anchors;

    // An approved projection can outlive a selection. Withdraw dependent results
    // when re-reading the same record no longer yields the original evidence.
    private void DiscardComparisons(AuditEvent row)
    {
        bool SameRecord(CompareSpec? plan) => plan != null && candidates.TryGetValue(plan.Row,out var selectedRow) &&
            selectedRow.RecordId == row.RecordId && selectedRow.Table == row.Table;
        if (SameRecord(anchors)) { anchors = null; comparison = null; }
        if (SameRecord(pinnedComparison?.Plan)) { pinnedComparison = null; restoredComparison = null; }
    }

    private async Task AnalyzeAsync(AuditEvent row, JsonElement body, string op,CancellationToken ct)
    {
        if (row.RecordId == null || row.Table == null) throw Invalid();
        var rows = candidates.Values.Where(e => e.RecordId == row.RecordId && e.Table == row.Table)
            .OrderBy(e => e.CreatedOn).ToArray();
        Anchor EventAnchor(string id,string before)
        {
            var e = Event(body.GetProperty(id).GetGuid());
            if (!rows.Contains(e)) throw Invalid();
            return new(e.CreatedOn,e.AuditId,Flag(body,before));
        }
        CompareSpec? plan = null;
        if (op == "compare")
        {
            var mode = Text(body,"mode");
            if (mode is not ("events" or "dates" or "now")) throw Invalid();
            Anchor left = mode == "events" ? EventAnchor("leftId","beforeLeft") : new(AuditRequest.Date(body,"from"));
            Anchor? right = mode switch
            {
                "events" => EventAnchor("rightId","beforeRight"),
                "dates" => new(AuditRequest.Date(body,"to")),
                _ => null
            };
            plan = new(row.AuditId,mode,left,right,Flag(body,"recordedOnly"));
        }
        await AnalyzeRecordAsync(row,rows,plan,op == "lifecycle" ? Text(body,"field") : null,ct);
    }

    private async Task AnalyzeRecordAsync(AuditEvent row, AuditEvent[] rows, CompareSpec? plan, string? field,CancellationToken ct)
    {
        // Bound detail expansion independently of the number of summaries loaded.
        foreach (var e in rows.Where(e => !details.ContainsKey(e.AuditId) && !gaps.Contains(e.AuditId)).Take(20))
            await ReadDetailAsync(e,ct);
        var history = rows.Select(e => new Evidence(e,details.GetValueOrDefault(e.AuditId))).ToArray();
        var complete = spec != null && spec.Query is { ActorId:null,Operation:null,TransactionId:null } &&
            !More && window == null && !cancelled && history.All(x => x.Detail is {Partial:false});
        if (!complete) notice = "Partial history. Only supported observations are shown. Repeat to check up to 20 more events.";
        if (plan == null)
        {
            lifecycle = AuditHistory.Lifecycle(history,field!,complete).Select(x => new
                {
                    eventId = Handle(x.Event.AuditId), at = x.Event.CreatedOn, actor = Actor(x.Event.ActorId),
                    x.Before,x.After,x.Note
                }).ToArray();
            return;
        }
        anchors = plan;
        var names = history.SelectMany(x => x.Detail?.Changes ?? []).Select(c => c.Field).Distinct().Order().ToArray();
        IReadOnlyDictionary<string,AuditValue>? current = null;
        var meta = await MetadataAsync(row.Table!,ct);
        if (plan.Mode == "now")
        {
            var fields = names.Where(f => AuditPrivacy.Readable(meta,f) && !Hidden(row.Table,f)).Take(100).ToArray();
            if (fields.Length > 0)
            {
                try
                {
                    current = ServiceOnly
                        ? await ManagedAsync<Dictionary<string,AuditValue>>("current",new { row.Table,row.RecordId,fields },ct)
                        : await reader.AuditCurrentAsync(Live.Target,Live.Token,meta!,row.RecordId!.Value,fields,ct);
                }
                catch (DataverseException ex) when (Missing(ex)) { }
            }
            if (current == null) notice = "Current record unavailable. This alone does not establish deletion.";
            else notice = $"Current observation at {DateTimeOffset.UtcNow:u}. Unavailable fields are unknown.";
        }
        comparison = names.Select(name =>
        {
            FieldPoint At(Anchor point)
            {
                var inRange = spec != null && point.At >= spec.Query.From && point.At < spec.Query.To;
                var observed = AuditEvidence.At(history,name,point,complete && inRange,plan.RecordedOnly);
                return privacy && observed.Source is {} id ? observed with { Source = Handle(id) } : observed;
            }
            var right = plan.Right != null ? At(plan.Right) :
                AuditEvidence.Point(Safe(meta,name,current?.GetValueOrDefault(name)),null,"Observed");
            return AuditEvidence.Compare(name,At(plan.Left),right);
        }).ToArray();
    }
}
