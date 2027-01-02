using System.Text.Json;
using Studio.Audit;
using Studio.Dataverse;
using Studio.Identity;

namespace Studio.Desktop;

// One serialized investigation per verified desktop lease. Store projected changes only.
// Only the native process can follow a cursor, read an original or choose a report destination.
internal sealed partial class AuditWorkspace(DesktopWorkspace tab, DataverseClient reader, HttpClient http,
    nint owner, string? directory)
{
    internal readonly SemaphoreSlim Serial = new(1,1);
    internal Func<nint,string,CancellationToken,Task<string?>> SaveAs { get; init; } = AuditPrompt.SaveAsync;
    internal Func<nint,string,CancellationToken,Task<bool>> Confirm { get; init; } = AuditPrompt.ConfirmAsync;
    internal CancellationTokenSource? Running;
    private LiveAccess Live => tab.Live;
    private Guid searchId = Guid.NewGuid();
    private SearchSpec? spec;
    private AuditQuery? window;
    private AuditCursor? cursor;
    private Guid? managedCursor;
    private int pages;
    private bool privacy, cancelled;
    private string? notice;
    private AuditSettings settings = AuditSettings.Default;
    private readonly Dictionary<Guid,AuditEvent> candidates = [];
    private readonly Dictionary<Guid,AuditDetail> details = [];
    private readonly Dictionary<string,AuditTable?> tables = [];
    private readonly HashSet<Guid> matches = [], gaps = [];
    private readonly HashSet<Guid> historicalMatches = [];
    private Dictionary<Guid,Guid> deletionEvidence = [];
    private bool DeletionScan => spec is { Field: not null, Query.Operation: 3 };
    private readonly Dictionary<Guid,Guid> aliases = [];
    private readonly Dictionary<Guid,int> actors = [];
    private Guid? selected;
    private object? traces, records, lifecycle;
    private Comparison[]? comparison;
    private string? report;
    private bool More => !cancelled && (Pending > 0 || window != null && pages < (policy?.MaxPages ?? 40));
    private readonly Queue<Guid> pending = [];
    private int Pending => pending.Count;
    private int Checked => candidates.Count - gaps.Count(candidates.ContainsKey) - Pending;

    internal void Interrupt(Guid? expected)
    {
        if (expected != null && expected != searchId) return;
        try { Running?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private static DesktopError Invalid() => new("This audit selection is no longer available. Refresh the search.");
    private static string Text(JsonElement body, string name) => body.GetProperty(name).GetString() ?? throw Invalid();
    private static bool Flag(JsonElement body, string name) => body.TryGetProperty(name,out var value) && value.GetBoolean();
    private static bool Missing(DataverseException ex) => ex.StatusCode is 403 or 404 &&
        ex.Code is not ("user_mismatch" or "organization_mismatch");
    private Guid Handle(Guid id)
    {
        if (!privacy) return id;
        if (!aliases.TryGetValue(id,out var handle)) aliases[id] = handle = Guid.NewGuid();
        return handle;
    }
    private AuditEvent Event(Guid id) => candidates.Values.FirstOrDefault(e =>
        matches.Contains(e.AuditId) && Handle(e.AuditId) == id) ?? throw Invalid();
    private string Actor(Guid? id)
    {
        if (id == null || privacy) return "Unknown actor";
        if (!actors.TryGetValue(id.Value,out var index)) actors[id.Value] = index = actors.Count+1;
        return $"Actor {index}";
    }
    private object State(AuditDetail? revealed = null)
    {
        if (paused) return new
        {
            paused, notice, graceUntil = lastVerified.AddMinutes(policy!.GraceMinutes),
            events = candidates.Values.Where(e => matches.Contains(e.AuditId)).Select(e => new
            {
                id = Guid.NewGuid(), at = e.CreatedOn, table = e.Table ?? "Unknown",
                operation = e.OperationLabel, actor = "Hidden"
            }).ToArray()
        };
        var events = candidates.Values.Where(e => matches.Contains(e.AuditId))
            .OrderByDescending(e => e.CreatedOn).ThenByDescending(e => e.AuditId).Select(e => new
            {
                id = Handle(e.AuditId), at = e.CreatedOn, table = e.Table ?? "Unknown",
                evidenceId = deletionEvidence.TryGetValue(e.AuditId,out var source) && source != e.AuditId
                    ? Handle(source) : (Guid?)null,
                recordId = privacy || e.IsTableAuditChange ? null : e.RecordId, actor = Actor(e.ActorId),
                caller = !privacy && e.CallingUserId.HasValue ? Actor(e.CallingUserId) : null,
                operation = e.OperationLabel, e.Action, tableAuditChange = e.IsTableAuditChange,
                transactionId = e.TransactionId is Guid tx && tx != Guid.Empty ? Handle(tx) : (Guid?)null,
                fields = details.GetValueOrDefault(e.AuditId)?.Changes.Select(c => c.Field).ToArray()
            }).ToArray();
        return new
        {
            searchId, events, more = More, @checked = Checked, unavailable = gaps.Count,
            pending = Pending, privacy, settings, cases = privacy ? [] : Cases(),
            detail = selected is Guid id ? ProjectDetail(candidates[id],revealed) : null,
            notice, comparison, lifecycle, traces, records, report,
            managed = policy == null ? null : new { policy.Sharing, policy.CanShare, policy.CanDelete, policy.Archives },
            shared = privacy ? null : shared,
            sharedEvidence = privacy ? null : sharedEvidence,
            restoredQuery = privacy ? null : restoredQuery,
            restoredComparison = privacy ? null : restoredComparison,
            pinnedComparison = ProjectPin(),
            paused, incomplete = cancelled || window != null && !More,
            coveredFrom = window?.To ?? spec?.Query.From, coveredTo = spec?.Query.To
        };
    }

    private void ClearSelection()
    {
        selected = null;
        traces = records = lifecycle = null;
        comparison = null;
        anchors = null;
        report = null;
        preview = null;
        shared = null;
    }

    private void Reset(SearchSpec? search = null)
    {
        sessionConsent = false;
        opened = null; openShared = null;
        restoredQuery = restoredComparison = sharedEvidence = null;
        pinnedComparison = null;
        ClearSelection();
        searchId = Guid.NewGuid();
        candidates.Clear(); matches.Clear(); gaps.Clear(); pending.Clear(); details.Clear();
        tables.Clear(); actors.Clear(); aliases.Clear();
        historicalMatches.Clear(); deletionEvidence.Clear();
        cursor = null; managedCursor = null; pages = 0; cancelled = false;
        spec = search;
        window = search == null ? null : Window(search.Query,search.Query.To);
    }

    private static AuditQuery Window(AuditQuery query, DateTimeOffset to) =>
        query with { To = to, From = to-query.From > TimeSpan.FromDays(7) ? to.AddDays(-7) : query.From };

    internal async Task<object> ExecuteAsync(string op, JsonElement body, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        notice = null;
        if (body.TryGetProperty("searchId",out var id) && id.GetGuid() != searchId) throw Invalid();
        if (op is "mask" or "state" or "privacy" or "settings")
        {
            sessionConsent = false;
            opened = null;
            restoredQuery = restoredComparison = sharedEvidence = null;
            pinnedComparison = null;
            ClearSelection();
        }
        if (op == "privacy")
        {
            privacy = body.GetProperty("enabled").GetBoolean();
            details.Clear();
            if (spec?.Value != null) Reset();
        }
        if (!await AuthorizeAsync(op,ct)) return State();
        if (openShared is Guid sharedId && op != "start")
            await CheckSharedAsync(sharedId,ct);
        LoadStore();
        if (body.TryGetProperty("searchId",out id) && id.GetGuid() != searchId) throw Invalid();
        var row = body.TryGetProperty("eventId",out var eventId) ? Event(eventId.GetGuid()) : null;
        if (op is not ("export" or "heartbeat")) { report = null; preview = null; }
        // Originals can only enter this response. The workspace retains the masked projection.
        AuditDetail? revealed = null;
        switch (op)
        {
            case "heartbeat": case "state": case "mask": case "privacy": break;
            case "settings":
                var next = AuditRequest.Settings(body.GetProperty("settings"));
                if (policy != null) next = settings with { Hidden = next.Hidden };
                UpdateStore(store => store with { Settings = next },ct);
                Reset();
                notice = "Privacy settings updated. Run a new search to apply them.";
                break;
            case "start":
                var search = AuditRequest.Parse(body.GetProperty("query"),Live.Target.Environment.ResourceOrigin,
                    policy?.MaxDays ?? 30,policy?.PageSize ?? 100);
                if (search.Value != null && privacy) throw new DesktopError("Value matching is disabled in Privacy mode.");
                Reset(search);
                if (search.Query.Table is {} name)
                {
                    var table = await MetadataAsync(name,ct);
                    if (table?.AuditingEnabled == false)
                        notice = "Auditing is currently off for this table. Older events may still be available.";
                    if (search.Field != null && !AuditPrivacy.Readable(table,search.Field))
                        throw new DesktopError("This field is unavailable. Check metadata access and its logical name.");
                }
                await NextAsync(ct);
                break;
            case "find":
                if (privacy || ServiceOnly) throw new DesktopError("Use a table and record ID for this connection.");
                var definition = await MetadataAsync(Text(body,"table").ToLowerInvariant(),ct);
                if (definition?.PrimaryName is not {} primary || !AuditPrivacy.Readable(definition,primary) ||
                    Hidden(definition.Table,primary)) throw new DesktopError("Record search is unavailable for this table.");
                var hits = await reader.FindAuditRecordsAsync(Live.Target,Live.Token,definition,Text(body,"text"),ct);
                records = hits.Select(r => new { table = definition.Table, id = r.RecordId, name = "Masked record" }).ToArray();
                break;
            case "next":
                if (!More) throw Invalid();
                await NextAsync(ct);
                break;
            case "cancel":
                cancelled = true; cursor = null; managedCursor = null;
                notice = "Search cancelled. Coverage is incomplete.";
                break;
            case "transaction":
                if (row?.TransactionId is not Guid tx || tx == Guid.Empty) throw Invalid();
                var range = spec?.Query ?? new(row.CreatedOn.AddHours(-1),row.CreatedOn.AddHours(1));
                Reset(new(new(range.From,range.To,TransactionId:tx,PageSize:policy?.PageSize ?? 100),null,null));
                await NextAsync(ct);
                notice = "Expanded to all permitted records with this transaction ID within the date range.";
                break;
            case "inspect":
                ClearSelection();
                await ReadDetailAsync(row!,ct);
                selected = row!.AuditId;
                if (!privacy && !row.IsTableAuditChange && (policy == null ? settings.AutoTrace : policy.TraceLookup == "auto"))
                    await TracesAsync(row,ct);
                break;
            case "traces": await TracesAsync(row!,ct); break;
            case "reveal": revealed = await RevealAsync(row!,Text(body,"field"),ct); break;
            case "revealAll": revealed = await RevealAsync(row!,null,ct); break;
            case "compare": case "lifecycle": await AnalyzeAsync(row!,body,op,ct); break;
            case "pinComparison":
                if (privacy || anchors == null || comparison == null) throw Invalid();
                pinnedComparison = new(anchors with { ChangedOnly = Flag(body,"changedOnly") },comparison,Rechecked:spec == null);
                break;
            default: await CaseAsync(op,body,ct); break;
        }
        ct.ThrowIfCancellationRequested();
        if (op is not ("state" or "heartbeat")) await AuthorizeAsync("verify",ct);
        if (revealed != null) LoadStore();
        ct.ThrowIfCancellationRequested();
        return State(revealed);
    }

    private async Task NextAsync(CancellationToken ct)
    {
        if (window != null && Pending == 0)
        {
            var query = window;
            var batch = await PageAsync(DeletionScan ? query with { Operation = null,ActorId = null } : query,ct);
            ct.ThrowIfCancellationRequested();
            pages++;
            foreach (var row in batch)
            {
                // Keep configuration in the timeline, outside record scans and their
                // coverage denominator. Deletion scans fetch unfiltered pages too.
                if (row.IsTableAuditChange && (spec!.Field != null || query.Operation != null || query.RecordId != null)) continue;
                if (!candidates.TryAdd(row.AuditId,row)) continue;
                if (spec!.Field == null) matches.Add(row.AuditId);
                else pending.Enqueue(row.AuditId);
            }
            if (cursor == null && managedCursor == null)
                window = query.From == spec!.Query.From ? null : Window(spec.Query,query.From);
            if (candidates.Count >= 1000 && More)
                notice = "Large search. Review coverage before loading more events.";
        }
        for (var i = 0; i < 10 && pending.TryPeek(out var key); i++)
        {
            var projected = await ReadDetailAsync(candidates[key],ct);
            ct.ThrowIfCancellationRequested();
            var change = projected?.Changes.FirstOrDefault(c => c.Field == spec!.Field);
            if (change != null && (spec!.Value == null || new[] { change.OldValue,change.NewValue }.Any(value =>
                value is { Truncated: false, Value: not null } && value.Kind is not ("unknown" or "masked") &&
                string.Equals(value.Value,spec.Value,StringComparison.OrdinalIgnoreCase))))
            {
                if (DeletionScan) historicalMatches.Add(key);
                else matches.Add(key);
            }
            else details.Remove(key);
            pending.Dequeue();
        }
        if (DeletionScan)
        {
            deletionEvidence = AuditHistory.Deletions(candidates.Values,historicalMatches,spec!.Query.ActorId);
            matches.Clear();
            matches.UnionWith(deletionEvidence.Keys);
            matches.UnionWith(deletionEvidence.Values);
            notice = "Showing matching deletions and supporting field changes within this date range.";
        }
        if (window != null && !More) notice = "Page limit reached. Coverage is incomplete. Narrow the dates and search again.";
    }
}
