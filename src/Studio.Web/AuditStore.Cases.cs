namespace Studio.Web;

// References and schema-only snapshots. The API never accepts saved field values or private note text.
internal sealed record AuditCaseCommand(string Action, Guid? OperationId = null, Guid? CaseId = null, int? Version = null,
    Guid[]? AuditIds = null, Guid? RecipientId = null, bool Snapshot = false, bool Archive = false,
    string? Annotation = null);
internal sealed record AuditSnapshot(Guid AuditId, string[] Fields);
internal sealed record AuditCaseView(Guid CaseId, int Version, bool Owner, DateTimeOffset Created, Guid[] AuditIds,
    string? Annotation, AuditSnapshot[] Snapshots, bool Archive, DateTimeOffset? SnapshotExpires,
    DateTimeOffset? AnnotationExpires);
internal sealed record AuditCaseList(AuditCaseView[] Items);

internal sealed partial class AuditStore
{
    private sealed class SharedCase
    {
        public required Guid Id { get; init; }
        public required Guid Owner { get; init; }
        public required Guid? ClientId { get; init; }
        public required DateTimeOffset Created { get; init; }
        public required Guid[] AuditIds { get; init; }
        public required DateTimeOffset SnapshotExpires { get; set; }
        public required DateTimeOffset NoteExpires { get; set; }
        public HashSet<Guid> Recipients { get; init; } = [];
        public int Version { get; set; } = 1;
        public AuditSnapshot[] Snapshots { get; set; } = [];
        public string? Annotation { get; set; }
        public bool Archive { get; set; }

        public void Expire(DateTimeOffset now, AuditPolicy policy)
        {
            if (SnapshotExpires > Created.AddDays(policy.SnapshotDays)) SnapshotExpires = Created.AddDays(policy.SnapshotDays);
            if (NoteExpires > Created.AddDays(policy.NoteDays)) NoteExpires = Created.AddDays(policy.NoteDays);
            if (SnapshotExpires <= now) Snapshots = [];
            if (!policy.Archive || Snapshots.Length == 0) Archive = false;
            if (NoteExpires <= now) Annotation = null;
        }

        public void Remove(AuditMember member)
        {
            if (ClientId != member.ClientId) return;
            if (Owner == member.ObjectId)
            {
                Recipients.Clear();
                Archive = false;
            }
            else Recipients.Remove(member.ObjectId);
        }

        public bool Visible(AuditMember m) => ClientId == m.ClientId &&
            (Owner == m.ObjectId || Recipients.Contains(m.ObjectId));
        public AuditCaseView View(AuditAccess access) => new(Id, Version, Owner == access.Member.ObjectId, Created,
            AuditIds, Annotation, Snapshots, Archive && access.Archives,
            Snapshots.Length > 0 ? SnapshotExpires : null, Annotation != null ? NoteExpires : null);
    }

    // Result objects are internal. Endpoints must recheck evidence through the recipient's own Dataverse
    // connection before returning them. Only independent archives can survive loss of that evidence.
    public AuditCaseList Cases(AuditAccess access, AuditCaseCommand cmd, AuditSnapshot[]? verified = null) =>
        Execute(access.Target.TenantId, access.Target.OrganizationId, doc =>
        {
            if (doc.Revision != access.Revision) throw Stale();
            var actor = access.Member.ObjectId;
            var client = access.Member.ClientId;
            var current = doc.Find(actor, client);
            if (current == null || !current.Has("read")) throw Forbidden();
            var authorized = new AuditAccess(doc.Target, doc.Revision, doc.Policy, current);
            if (!authorized.Sharing) throw Forbidden();
            SharedCase Find(Guid? id) => doc.Cases.SingleOrDefault(c => c.Id == id && c.Visible(current)) ?? throw Forbidden();
            AuditCaseList Return(SharedCase item) => new([item.View(authorized)]);
            if (cmd.Action == "list") return new AuditCaseList(doc.Cases.Where(c => c.Visible(current))
                .OrderByDescending(c => c.Created).Select(c => c.View(authorized)).ToArray());
            if (cmd.Action == "open") return Return(Find(cmd.CaseId));
            if (cmd.Action is not ("create" or "share" or "unshare" or "delete")) throw StudioError.Invalid();
            if (!authorized.CanShare) throw Forbidden();
            var op = cmd.OperationId ?? throw StudioError.Invalid();
            var payload = new { client, cmd };
            if (cmd.Action == "delete" && !authorized.CanDelete) throw Forbidden();
            if (cmd.Archive && (!cmd.Snapshot || !authorized.Archives)) throw Forbidden();
            if (doc.Retry(actor, op, payload) is { } previous)
                return previous.Result == null ? new AuditCaseList([]) : Return(Find(previous.Result));
            SharedCase item;
            if (cmd.Action == "create")
            {
                if (cmd.AuditIds is not { Length: > 0 and <= 10 } ids || ids.Contains(Guid.Empty) ||
                    ids.Distinct().Count() != ids.Length || cmd.Annotation is not (null or "review" or "verified" or "follow-up") ||
                    verified == null || !verified.Select(e => e.AuditId).SequenceEqual(ids) ||
                    cmd.CaseId != null || cmd.RecipientId != null) throw StudioError.Invalid();
                if (doc.Cases.Count >= 500 || doc.Cases.Count(c => c.Owner == actor) >= 50)
                    throw new StudioError(429, "audit_limit", "The shared case limit was reached.");
                var now = Now;
                item = new SharedCase
                {
                    Id = Guid.NewGuid(), Owner = actor, ClientId = client, Created = now, AuditIds = ids,
                    Snapshots = cmd.Snapshot ? verified : [], Annotation = cmd.Annotation, Archive = cmd.Archive,
                    SnapshotExpires = now.AddDays(doc.Policy.SnapshotDays), NoteExpires = now.AddDays(doc.Policy.NoteDays)
                };
                doc.Cases.Add(item);
            }
            else
            {
                item = Find(cmd.CaseId);
                if (item.Owner != actor) throw Forbidden();
                if (item.Version != cmd.Version) throw Stale();
                if (cmd.Action == "delete")
                {
                    doc.Cases.Remove(item);
                    doc.Deleted.Add(item.Id);
                    doc.Record(actor, op, payload);
                    return new AuditCaseList([]);
                }
                if (cmd.RecipientId is not Guid recipient || recipient == actor) throw Forbidden();
                if (cmd.Action == "unshare")
                {
                    if (item.Recipients.Remove(recipient)) item.Version++;
                }
                else
                {
                    var other = doc.Find(recipient, client);
                    if (other == null || !other.Has("share") && !other.Has("receive")) throw Forbidden();
                    if (item.Recipients.Add(recipient)) item.Version++;
                }
            }
            doc.Record(actor, op, payload, item.Id);
            return Return(item);
        });
}
