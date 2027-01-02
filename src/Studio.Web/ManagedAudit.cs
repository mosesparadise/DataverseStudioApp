using Microsoft.Extensions.Caching.Memory;
using Studio.Audit;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed record ManagedRequest(Guid TenantId, Guid OrganizationId, Guid SessionId, int Revision,
    Guid? ClientId = null, Guid? InvitationId = null, AuditQuery? Query = null, Guid? Cursor = null,
    Guid? AuditId = null, string? Table = null, string? Action = null, Guid? OperationId = null,
    Guid? CaseId = null, int? Version = null, Guid[]? AuditIds = null, Guid? RecipientId = null,
    bool Snapshot = false, bool Archive = false, string? Annotation = null, Guid? RecordId = null, string[]? Fields = null,
    int Protocol = 0);

internal sealed class ManagedAudit(IAuditIdentity bearer, AuditStore store, StudioSessions sessions,
    DataverseClient dataverse, TimeProvider clock) : IDisposable
{
    private sealed record Scope(Guid Tenant, Guid Org, Guid Operator, Guid? Application, Guid Caller,
        Guid Generation, int Revision, long? Assignment, long? Credential);
    private sealed record Continuation(AuditCursor Cursor, int Page);
    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = 32 * 1024 * 1024 });

    public void Dispose() => cache.Dispose();

    private void Save(object key, object value, int size) =>
        cache.Set(key, value, new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10), Size = size });

    public async Task<object> ExecuteAsync(string assertion, string action, ManagedRequest request, CancellationToken ct)
    {
        if (request.Protocol != 1 || request.SessionId == Guid.Empty || request.OrganizationId == Guid.Empty || request.Revision < 0 ||
            action != "policy" && (request.Revision == 0 || request.InvitationId != null)) throw StudioError.Invalid();
        var actor = await bearer.AuthenticateAsync(assertion, request.TenantId, ct);
        var human = actor.Human;
        var app = request.ClientId;
        var access = store.Authorize(request.TenantId, request.OrganizationId, human.ObjectId, app,
            request.Revision, request.InvitationId);
        var target = access.Target;
        var assignment = app is Guid client ? sessions.Assigned(human, target, client) : null;
        void Check()
        {
            ct.ThrowIfCancellationRequested();
            if (clock.GetUtcNow() >= actor.Expires) throw StudioError.SignIn();
            store.Authorize(target.TenantId, target.OrganizationId, human.ObjectId, app, access.Revision);
            if (assignment != null && assignment != sessions.Assigned(human, target, assignment.App.ClientId))
                throw AuditStore.Stale();
        }
        var token = assignment == null
            ? await bearer.DelegateAsync(target, assertion, ct)
            : await sessions.AssignedTokenAsync(human, assignment, ct);
        Check();
        var verified = await sessions.CheckAuditCallerAsync(target, assignment?.App.UserId, token, ct);
        var scope = new Scope(target.TenantId, target.OrganizationId, human.ObjectId, app, verified.UserId,
            request.SessionId, access.Revision, assignment?.Revision, assignment?.App.Revision);
        Check();
        if (action == "policy")
        {
            Save(scope, true, 512);
            return access.View(verified.UserId);
        }
        if (!cache.TryGetValue(scope, out _)) throw AuditStore.Stale();
        object result = action switch
        {
            "search" => await Search(),
            "byId" => await ById(),
            "metadata" => await dataverse.AuditMetadataAsync(verified, token, request.Table ?? throw StudioError.Invalid(), ct),
            "current" => await Current(),
            "detail" => await Detail(),
            "cases" => await Cases(),
            _ => throw StudioError.Invalid()
        };
        Check();
        return result;

        void Remember(AuditEvent row)
        {
            Save((scope, row.AuditId, "event"), row, 1024);
            if (row.RecordId is Guid recordId && row.Table != null)
                Save((scope, recordId, row.Table, "record"), true, 512);
        }
        AuditEvent Event(Guid id) => cache.Get<AuditEvent>((scope, id, "event")) ?? throw AuditStore.Stale();

        async Task<AuditEvent> ById()
        {
            var row = await dataverse.AuditByIdAsync(verified, token, request.AuditId ?? throw StudioError.Invalid(), ct);
            Remember(row);
            return row;
        }

        async Task<object> Search()
        {
            var query = request.Query ?? throw StudioError.Invalid();
            if (query.To - query.From > TimeSpan.FromDays(access.Policy.MaxDays) || query.PageSize > access.Policy.PageSize)
                throw StudioError.Invalid();
            var cursor = request.Cursor is Guid id
                ? cache.Get<Continuation>((scope, id, "cursor")) ?? throw AuditStore.Stale() : null;
            var page = (cursor?.Page ?? 0) + 1;
            if (page > access.Policy.MaxPages) throw new StudioError(429, "audit_limit", "The page limit was reached.");
            var batch = await dataverse.AuditPageAsync(verified, token, query, cursor?.Cursor, ct);
            Check();
            foreach (var row in batch.Rows) Remember(row);
            Guid? next = null;
            if (batch.Next != null)
            {
                next = Guid.NewGuid();
                Save((scope, next.Value, "cursor"), new Continuation(batch.Next, page), 32768 * page);
            }
            if (request.Cursor != null) cache.Remove((scope, request.Cursor.Value, "cursor"));
            return new { batch.Rows, Next = next };
        }

        async Task<AuditDetail> Detail()
        {
            var row = Event(request.AuditId ?? throw StudioError.Invalid());
            var detail = await dataverse.AuditDetailAsync(verified, token, row, ct);
            AuditTable? metadata = null;
            if (row.Table != null && detail.Changes.Count != 0)
            {
                Check();
                try { metadata = await dataverse.AuditMetadataAsync(verified, token, row.Table, ct); }
                catch (DataverseException ex) when (ex.StatusCode is 403 or 404) { /* All values stay masked. */ }
            }
            return Project(access.Policy, row.Table, metadata, detail);
        }

        async Task<IReadOnlyDictionary<string, AuditValue>> Current()
        {
            if (request.RecordId is not Guid id || request.Table is not string name ||
                request.Fields is not {Length: > 0 and <= 100} fields || !cache.TryGetValue((scope, id, name, "record"), out _))
                throw AuditStore.Forbidden();
            var table = await dataverse.AuditMetadataAsync(verified, token, name, ct);
            Check();
            var data = await dataverse.AuditCurrentAsync(verified, token, table, id, fields, ct);
            return data.ToDictionary(pair => pair.Key, pair => ProjectValue(access.Policy, table, pair.Key, pair.Value)!);
        }

        async Task<AuditCaseList> Cases()
        {
            if (!access.Sharing) throw AuditStore.Forbidden();
            var cmd = new AuditCaseCommand(request.Action ?? "", request.OperationId, request.CaseId, request.Version,
                request.AuditIds, request.RecipientId, request.Snapshot, request.Archive, request.Annotation);
            if (!access.CanShare && cmd.Action is not ("open" or "list")) throw AuditStore.Forbidden();
            if (cmd.Archive && !access.Archives) throw AuditStore.Forbidden();
            var selected = new List<AuditSnapshot>();
            if (cmd.Action == "create")
            {
                if (cmd.AuditIds is not { Length: > 0 and <= 10 } ||
                    cmd.Annotation is not (null or "review" or "verified" or "follow-up")) throw StudioError.Invalid();
                foreach (var id in cmd.AuditIds)
                {
                    var candidate = Event(id);
                    Check();
                    var row = await dataverse.AuditByIdAsync(verified, token, id, ct);
                    if (row != candidate) throw AuditStore.Stale();
                    var fields = Array.Empty<string>();
                    if (cmd.Snapshot)
                    {
                        Check();
                        var detail = await dataverse.AuditDetailAsync(verified, token, row, ct);
                        fields = detail.Changes.Select(c => c.Field).Distinct().Order().Take(128).ToArray();
                    }
                    selected.Add(new(id, fields));
                }
            }
            if (cmd.Action is "open" or "share")
            {
                // Verify current access to the source before a grant is recorded or evidence is returned.
                var open = new AuditCaseCommand("open", CaseId: cmd.CaseId);
                var item = store.Cases(access, open).Items.Single();
                if (cmd.Action == "share" && !item.Owner) throw AuditStore.Forbidden();
                foreach (var id in item.AuditIds)
                {
                    try
                    {
                        Check();
                        var row = await dataverse.AuditByIdAsync(verified, token, id, ct);
                        if (item.Snapshots.Length > 0)
                        {
                            Check();
                            await dataverse.AuditDetailAsync(verified, token, row, ct);
                        }
                        Remember(row);
                    }
                    catch (DataverseException ex) when (item.Archive && ex.StatusCode is 403 or 404)
                    { /* Independently authorized schema-only archive. */ }
                }
                Check();
                var current = store.Cases(access, open);
                if (current.Items[0].Version != item.Version || current.Items[0].Archive != item.Archive)
                    throw AuditStore.Stale();
                if (cmd.Action == "open") return current;
            }
            Check();
            var list = store.Cases(access, cmd, selected.ToArray());
            // Only open returns evidence. Picker and mutation acknowledgements contain handles and dates.
            return new(list.Items.Select(c => c with { AuditIds = [], Snapshots = [], Annotation = null }).ToArray());
        }
    }

    internal static AuditValue? ProjectValue(AuditPolicy policy, AuditTable? metadata, string field, AuditValue? value)
    {
        var rule = policy.Fields.FirstOrDefault(r => r.Field == field && r.Table == metadata?.Table);
        return AuditPrivacy.Filter(metadata, field, value, hidden: rule?.Mask == true, reviewed: rule?.Mask == false);
    }

    internal static AuditDetail Project(AuditPolicy policy, string? table, AuditTable? metadata, AuditDetail detail)
    {
        if (table != metadata?.Table) metadata = null;
        AuditChange Safe(AuditChange change)
        {
            AuditValue? Value(AuditValue? value) => ProjectValue(policy, metadata, change.Field, value);
            return new(change.Field, Value(change.OldValue), Value(change.NewValue));
        }
        return new(detail.Kind, detail.Changes.Select(Safe).ToArray())
        {
            Partial = detail.Partial,
            Links = detail.Links.Where(link => table != null && !policy.Fields.Any(rule =>
                rule.Mask && rule.Table == table && rule.Field == link.Relationship)).ToArray()
        };
    }
}
