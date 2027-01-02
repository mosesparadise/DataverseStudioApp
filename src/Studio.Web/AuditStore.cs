using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Studio.Dataverse;

namespace Studio.Web;

// One protected aggregate per verified tenant and organization. No data is selected by a caller-supplied URL.
// SQLite's immediate transaction serializes policy, access, retention and case decisions on this service host.
internal sealed partial class AuditStore : BackgroundService
{
    private readonly IDataProtectionProvider protection;
    private readonly string connection;
    private readonly string checkpoint;
    private readonly TimeProvider clock;
    private DateTimeOffset Now => clock.GetUtcNow();
    internal static StudioError Forbidden() => new(403, "audit_forbidden",
        "Audit access is unavailable. Check the selected Microsoft account, environment and assignment.");
    internal static StudioError Stale() => new(409, "audit_revision",
        "Access or the selected version changed. Reload the policy and start again.");
    private static StudioError Unavailable() => new(503, "audit_store",
        "Studio could not verify the audit policy. Ask the administrator to check the protected store.");

    private sealed record Receipt(Guid Actor, Guid Operation, string Digest, Guid? Result);
    private sealed class Document
    {
        public required DataverseEnvironment Target { get; init; }
        public int Revision { get; set; }
        public AuditPolicy Policy { get; set; } = AuditPolicy.Default;
        public AuditProposal? Pending { get; set; }
        public List<AuditMember> Members { get; init; } = [];
        public List<AuditInvitation> Invitations { get; init; } = [];
        public List<AuditDecision> History { get; init; } = [];
        public List<Receipt> Receipts { get; init; } = [];
        public List<SharedCase> Cases { get; init; } = [];
        public HashSet<Guid> Deleted { get; init; } = [];
        public AuditMember? Find(Guid human, Guid? application) =>
            Members.SingleOrDefault(m => m.ObjectId == human && m.ClientId == application);

        public Receipt? Retry(Guid actor, Guid operation, object request)
        {
            if (operation == Guid.Empty) throw StudioError.Invalid();
            var previous = Receipts.SingleOrDefault(r => r.Actor == actor && r.Operation == operation);
            if (previous != null && previous.Digest != Digest(request)) throw Stale();
            return previous;
        }

        public void Record(Guid actor, Guid operation, object request, Guid? result = null)
        {
            if (Receipts.Count >= 20000) throw Unavailable();
            Receipts.Add(new(actor, operation, Digest(request), result));
        }

        private static string Digest(object request) =>
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));
    }

    public AuditStore(IDataProtectionProvider protection, IConfiguration config, TimeProvider clock)
    {
        this.clock = clock;
        this.protection = protection;
        var folder = config["Studio:Audit:Directory"];
        if (string.IsNullOrWhiteSpace(folder) || !Path.IsPathFullyQualified(folder) || !Directory.Exists(folder))
            throw new InvalidOperationException("Studio:Audit:Directory must be an existing, protected absolute directory.");
        var file = Path.Combine(folder, "audit.db");
        var guard = config["Studio:Audit:CheckpointDirectory"] ?? folder;
        if (!Path.IsPathFullyQualified(guard) || !Directory.Exists(guard))
            throw new InvalidOperationException("The audit checkpoint directory must already exist.");
        checkpoint = Path.Combine(guard, "audit.checkpoint");
        if (File.Exists(file) != File.Exists(checkpoint)) throw Unavailable();
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = file, Pooling = false, DefaultTimeout = 3, Mode = SqliteOpenMode.ReadWriteCreate
        };
        using var db = new SqliteConnection(builder.ConnectionString);
        db.Open();
        Attach(db);
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "PRAGMA user_version";
        var version = Convert.ToInt32(cmd.ExecuteScalar());
        if (version == 0)
        {
            cmd.CommandText = """
                CREATE TABLE environments(tenant TEXT NOT NULL,org TEXT NOT NULL,body BLOB NOT NULL,PRIMARY KEY(tenant,org));
                CREATE TABLE guard.current(tenant TEXT NOT NULL,org TEXT NOT NULL,digest BLOB NOT NULL,PRIMARY KEY(tenant,org));
                PRAGMA user_version=1;
                PRAGMA guard.user_version=1;
                """;
            cmd.ExecuteNonQuery();
        }
        else if (version != 1) throw Unavailable();
        cmd.CommandText = "PRAGMA guard.user_version";
        if (Convert.ToInt32(cmd.ExecuteScalar()) != 1) throw Unavailable();
        tx.Commit();
        builder.Mode = SqliteOpenMode.ReadWrite;
        connection = builder.ConnectionString;
    }

    // Keep the latest protected digest outside the data backup. Restoring a deleted case (or an older
    // grant) without its current checkpoint must lock that environment until the operator reconciles it.
    private void Attach(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        command.CommandText = "ATTACH DATABASE $path AS guard";
        command.Parameters.AddWithValue("$path", checkpoint);
        command.ExecuteNonQuery();
        foreach (var pragma in new[] { "PRAGMA main.journal_mode", "PRAGMA guard.journal_mode" })
        {
            command.CommandText = pragma;
            if (command.ExecuteScalar() as string != "delete") throw Unavailable();
        }
    }

    private T Execute<T>(Guid tenant, Guid org, Func<Document, T> run, DataverseEnvironment? enrol = null)
    {
        if (tenant == Guid.Empty || org == Guid.Empty || tenant == StudioAuth.Personal) throw Forbidden();
        try
        {
            using var db = new SqliteConnection(connection);
            db.Open();
            Attach(db);
            using var tx = db.BeginTransaction();
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT body FROM environments WHERE tenant=$t AND org=$o";
            cmd.Parameters.AddWithValue("$t", tenant.ToString("N"));
            cmd.Parameters.AddWithValue("$o", org.ToString("N"));
            var protector = protection.CreateProtector("Studio.Audit.v1", tenant.ToString("N"), org.ToString("N"));
            var encrypted = cmd.ExecuteScalar() as byte[];
            var guard = protector.CreateProtector("checkpoint");
            cmd.CommandText = "SELECT digest FROM guard.current WHERE tenant=$t AND org=$o";
            var digest = cmd.ExecuteScalar() as byte[];
            if ((encrypted == null) != (digest == null) ||
                encrypted != null && !guard.Unprotect(digest!).AsSpan().SequenceEqual(SHA256.HashData(encrypted)))
                throw Unavailable();
            var bytes = encrypted != null ? protector.Unprotect(encrypted) : null;
            var doc = bytes != null ? JsonSerializer.Deserialize<Document>(bytes) ?? throw Unavailable()
                : enrol != null ? new Document { Target = enrol } : throw Forbidden();
            if (doc.Target.TenantId != tenant || doc.Target.OrganizationId != org) throw Unavailable();
            Expire(doc);
            var result = run(doc);
            if (doc.Revision > 0)
            {
                var body = JsonSerializer.SerializeToUtf8Bytes(doc);
                if (body.Length > 8 * 1024 * 1024) throw Unavailable();
                if (bytes == null || !body.AsSpan().SequenceEqual(bytes))
                {
                    var next = protector.Protect(body);
                    cmd.CommandText = """
                        INSERT OR REPLACE INTO environments(tenant,org,body) VALUES($t,$o,$b);
                        INSERT OR REPLACE INTO guard.current(tenant,org,digest) VALUES($t,$o,$d);
                        """;
                    cmd.Parameters.AddWithValue("$b", next);
                    cmd.Parameters.AddWithValue("$d", guard.Protect(SHA256.HashData(next)));
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
            return result;
        }
        catch (Exception ex) when (ex is CryptographicException or SqliteException or JsonException or IOException)
        { throw Unavailable(); }
    }

    private void Expire(Document doc)
    {
        doc.Invitations.RemoveAll(i => !i.Accepted && i.Expires <= Now);
        foreach (var item in doc.Cases) item.Expire(Now, doc.Policy);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var keys = new List<(Guid Tenant, Guid Org)>();
                using (var db = new SqliteConnection(connection))
                {
                    db.Open();
                    using var cmd = db.CreateCommand();
                    cmd.CommandText = "SELECT tenant,org FROM environments";
                    using var rows = cmd.ExecuteReader();
                    while (rows.Read()) keys.Add((Guid.Parse(rows.GetString(0)), Guid.Parse(rows.GetString(1))));
                }
                foreach (var (tenant, org) in keys)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    try { Execute(tenant, org, _ => true); }
                    catch (StudioError) { /* Access remains closed for unreadable documents. */ }
                }
            }
            catch (SqliteException) { /* Every read enforces expiry independently. */ }
        }
    }

    public AuditAdminState Administer(DataverseEnvironment target, Identity actor, bool administrator, AuditCommand cmd)
    {
        if (actor.TenantId != target.TenantId || actor.ObjectId == Guid.Empty) throw Forbidden();
        var id = actor.ObjectId;
        return Execute(target.TenantId, target.OrganizationId, doc =>
        {
            if (target.ApiOrigin != doc.Target.ApiOrigin || target.ResourceOrigin != doc.Target.ResourceOrigin ||
                !string.Equals(target.EnvironmentId, doc.Target.EnvironmentId, StringComparison.OrdinalIgnoreCase))
                throw Stale();
            if (!administrator && (doc.Find(id, null)?.Has("manager") != true ||
                cmd.Action is not ("describe" or "policy"))) throw Forbidden();
            if (cmd.Action != "describe" && doc.Retry(id, cmd.OperationId, cmd) == null)
            {
                if (doc.Revision != cmd.Revision || (cmd.Action == "enrol") != (doc.Revision == 0)) throw Stale();
                if (cmd.Reason is not ("policy-review" or "data-protection" or "access-review" or "retention-review"))
                    throw StudioError.Invalid();
                Apply(doc, id, administrator, cmd);
                doc.Revision++;
                doc.History.Add(new(id, Now, doc.Pending == null ? cmd.Action : "propose", doc.Revision, cmd.Reason));
                doc.Record(id, cmd.OperationId, cmd);
                Expire(doc);
            }
            return new AuditAdminState(administrator, doc.Revision, doc.Policy, doc.Pending,
                administrator ? doc.Members.ToArray() : [], administrator ? doc.Invitations.ToArray() : [],
                doc.History.TakeLast(50).Reverse().ToArray());
        }, administrator ? target : null);
    }

    private void Apply(Document doc, Guid id, bool admin, AuditCommand cmd)
    {
        var pending = doc.Pending;
        doc.Pending = null;
        switch (cmd.Action)
        {
            case "enrol": break;
            case "policy" when cmd.Policy is { } policy:
                policy.Validate();
                if (admin || policy.Tightens(doc.Policy)) doc.Policy = policy;
                else doc.Pending = new(Guid.NewGuid(), id, doc.Revision + 1, policy);
                break;
            case "approve":
            case "reject":
                if (pending == null || pending.Id != cmd.ProposalId || pending.Revision != doc.Revision ||
                    cmd.Policy != null || pending.Author == id) throw Stale();
                if (cmd.Action == "approve") doc.Policy = pending.Policy;
                break;
            case "grant":
            case "invite":
            case "revoke":
                var member = cmd.Member ?? throw StudioError.Invalid();
                member.Validate();
                bool Matches(AuditMember m) => m.ObjectId == member.ObjectId && m.ClientId == member.ClientId;
                if (cmd.Action == "invite")
                {
                    if (!member.Has("read")) throw StudioError.Invalid();
                    if (doc.Members.Any(Matches) || doc.Invitations.Any(i => Matches(i.Member))) throw Stale();
                    doc.Invitations.Add(new(Guid.NewGuid(), member, Now.AddDays(1)));
                    break;
                }
                doc.Invitations.RemoveAll(i => Matches(i.Member));
                doc.Members.RemoveAll(m => Matches(m));
                if (cmd.Action == "grant") doc.Members.Add(member);
                foreach (var item in doc.Cases)
                {
                    if (cmd.Action == "revoke" || !member.Has("share") && (!member.Has("receive") || item.Owner == member.ObjectId))
                        item.Remove(member);
                    if (item.Owner == member.ObjectId && item.ClientId == member.ClientId && !member.Has("archive"))
                        item.Archive = false;
                }
                break;
            default: throw StudioError.Invalid();
        }
    }

    public AuditAccess Authorize(Guid tenant, Guid org, Guid user, Guid? client, int revision, Guid? invitation = null) =>
        Execute(tenant, org, doc =>
        {
            if (user == Guid.Empty || client == Guid.Empty) throw Forbidden();
            if (invitation != null)
            {
                var invite = doc.Invitations.SingleOrDefault(i => i.Id == invitation && i.Member.ObjectId == user &&
                    i.Member.ClientId == client) ?? throw Forbidden();
                if (!invite.Accepted)
                {
                    doc.Invitations.Remove(invite);
                    doc.Invitations.Add(invite with { Accepted = true });
                    doc.Members.Add(invite.Member);
                    doc.Pending = null;
                    doc.History.Add(new(user, Now, "accept", ++doc.Revision, "access-review"));
                }
            }
            var member = doc.Find(user, client);
            if (member == null || !member.Has("read")) throw Forbidden();
            if (revision != 0 && doc.Revision != revision) throw Stale();
            return new AuditAccess(doc.Target, doc.Revision, doc.Policy, member);
        });
}
