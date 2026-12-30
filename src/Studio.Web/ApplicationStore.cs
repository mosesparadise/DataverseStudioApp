using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed record ApplicationAccess(bool Allowed, string Level, long Revision);
internal sealed record ApplicationListing(Guid Id, DataverseEnvironment Target, Guid ClientId, Guid UserId,
    string Name, string Kind, bool Shared, long Revision);
internal sealed record ApplicationAdmin(bool Administrator, bool AssignedOnly, long Revision,
    IReadOnlyList<ApplicationListing> Applications, IReadOnlyList<ApplicationGrant> Grants);
internal sealed record ApplicationGrant(Guid TenantId, Guid ObjectId, Guid ClientId, string Level, bool Manager);
internal sealed record ApplicationChange(string Action, long Revision, Guid? ClientId = null,
    Guid? TenantId = null, Guid? ObjectId = null, string? Level = null, bool? AssignedOnly = null);

// A rollback still needs owner-scoped deletion. Do not register application sign-in, contact the vault
// or create a missing database. The retirement queue is durable until the worker is enabled again.
internal sealed class DisabledApplicationCleanup(IDataProtectionProvider protection, IConfiguration config)
{
    public void Forget(Identity owner, SavedCard card)
    {
        try
        {
            if (card.Method == "microsoft" && card.CredentialId == null &&
                (card.PersonalCredentialHistory == false ||
                 card.PersonalCredentialHistory == null && !config.GetSection("Studio:Applications").Exists()))
            {
                // An unconfigured Microsoft-only deployment may never have had an application directory.
                try { File.GetAttributes(ApplicationStore.DirectoryFor(config)); }
                catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return; }
            }
            using var store = new ApplicationStore(protection, config, vault: null, development: false);
            store.ForgetEnvironment(owner, card.Target.TenantId, card.Target.OrganizationId);
        }
        catch (Exception ex) when (ex is StudioError or IOException or UnauthorizedAccessException)
        {
            throw new StudioError(503, "application_store",
                "Studio could not remove saved application credentials. The environment was kept. Contact the administrator.");
        }
    }
}

// Material is staged outside the session lock. Commit publishes one version using only the local transaction.
internal sealed class ApplicationStage(ApplicationStore store, Identity owner, ApplicationListing listing,
    long expectedPolicy, byte[] protectedData, string? remoteKey) : IAsyncDisposable
{
    private int completed;
    internal ApplicationStore Store => store;
    internal Identity Owner => owner;
    internal long ExpectedPolicy => expectedPolicy;
    internal byte[] ProtectedData => protectedData;
    internal string? RemoteKey => remoteKey;
    internal bool Published { get; set; }
    public ApplicationListing Listing => listing;
    public long Revision => Listing.Revision;

    public ValueTask DisposeAsync()
    {
        lock (this)
        {
            if (completed != 0) return ValueTask.CompletedTask;
            completed = 1;
            CryptographicOperations.ZeroMemory(protectedData);
            return Published || remoteKey == null ? ValueTask.CompletedTask : store.DiscardAsync(remoteKey);
        }
    }

    internal bool IsDisposed => completed != 0;
}

/// <summary>
/// Single-server policy and application store. The session layer authenticates the human and obtains fresh
/// administrator proof. This layer checks scope, assignment, ceilings and revisions inside each transaction.
/// </summary>
internal sealed partial class ApplicationStore : BackgroundService
{
    private const string Shared = "shared";
    private const string Deny = "Revoked";
    private readonly IDataProtectionProvider protection;
    private readonly string directory;
    private readonly Lock initialization = new();
    private bool initialized;

    private sealed record Policy(long Revision, bool AssignedOnly, List<ApplicationGrant> Grants);
    private sealed record Entry(ApplicationListing Listing, string Owner, byte[] Data, string? RemoteKey);

    // The single public constructor is used by the web host. A deployed reverse proxy can also be
    // on a loopback address, so the origin alone does not enable developer credential storage.
    public ApplicationStore(IDataProtectionProvider provider, IConfiguration config, IHostEnvironment host)
        : this(provider, config, ApplicationVault.Create(config), host.IsDevelopment()) { }

    internal ApplicationStore(IDataProtectionProvider provider, IConfiguration config)
        : this(provider, config, ApplicationVault.Create(config)) { }

    internal ApplicationStore(IDataProtectionProvider provider, IConfiguration config, IApplicationVault? vault,
        bool development = true)
    {
        protection = provider;
        this.vault = vault;
        local = development && vault == null && string.IsNullOrEmpty(config["Studio:Applications:VaultUri"]) &&
                Uri.TryCreate(config["Studio:Origin"], UriKind.Absolute, out var origin) &&
                origin.Scheme == Uri.UriSchemeHttps && origin.IsLoopback && origin.UserInfo.Length == 0;
        directory = DirectoryFor(config);
    }

    internal static string DirectoryFor(IConfiguration config) => config["Studio:Applications:Directory"] ??
        (config["Studio:CardDirectory"] is { } cards ? Path.Combine(cards, "applications") :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DataverseStudio", "applications"));

    private static string Scope(Guid tenant, Guid org) => tenant == Guid.Empty || org == Guid.Empty
        ? throw StudioError.Invalid() : $"{tenant:N}/{org:N}";
    private static string Scope(DataverseEnvironment target) => Scope(target.TenantId, target.OrganizationId);
    private static StudioError Forbidden() => new(403, "application_forbidden",
        "This application is not available to your account in this environment.");
    private static StudioError Unavailable() => new(503, "application_store",
        "Studio could not verify application access. Try again or contact the administrator.");

    private static SqliteConnection Connect(string path)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = path, Pooling = false, Mode = SqliteOpenMode.ReadWrite, DefaultTimeout = 3
        };
        var db = new SqliteConnection(builder.ConnectionString);
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    // Deployment operation only. A missing mount or a changed path at startup is not permission to reset policy.
    internal static void Provision(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathFullyQualified(directory) ||
            !Directory.Exists(directory) || Directory.EnumerateFileSystemEntries(directory).Any())
            throw new InvalidOperationException("Choose an existing, empty, absolute application directory.");
        CreateDatabase(Path.Combine(directory, "applications.db"));
    }

    private static void CreateDatabase(string path)
    {
        // Reserve the name exclusively. A failed setup leaves an unusable database, never a partial policy.
        using (File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
        using var db = Connect(path);
        using var tx = db.BeginTransaction();
        Execute(tx, """
            CREATE TABLE policy(scope TEXT PRIMARY KEY, payload BLOB NOT NULL);
            CREATE TABLE application(
                id TEXT PRIMARY KEY, scope TEXT NOT NULL, client TEXT NOT NULL, owner TEXT NOT NULL,
                revision INTEGER NOT NULL, metadata BLOB NOT NULL, material BLOB NOT NULL, remote TEXT,
                UNIQUE(scope, client, owner));
            CREATE INDEX app_owner ON application(owner, scope);
            CREATE TABLE assignment_index(
                person TEXT NOT NULL, manager INTEGER NOT NULL, scope TEXT NOT NULL, client TEXT NOT NULL,
                PRIMARY KEY(person,manager,scope,client));
            CREATE INDEX assignment_scope ON assignment_index(scope);
            CREATE TABLE retirement(
                name TEXT PRIMARY KEY, vault TEXT NOT NULL, after INTEGER NOT NULL);
            CREATE TABLE activity(
                at TEXT NOT NULL, scope TEXT NOT NULL, actor TEXT NOT NULL, action TEXT NOT NULL,
                client TEXT, subject TEXT, revision INTEGER NOT NULL);
            """);
        tx.Commit();
    }

    private SqliteConnection Open()
    {
        lock (initialization)
        {
            var path = Path.Combine(directory, "applications.db");
            if (!initialized && local && !File.Exists(path))
            {
                Directory.CreateDirectory(directory);
                CreateDatabase(path);
            }
            var db = Connect(path);
            try
            {
                if (initialized) return db;
                using var check = db.CreateCommand();
                check.CommandText = """
                    SELECT count(*) FROM sqlite_master WHERE type = 'table'
                    AND name IN ('policy','application','assignment_index','retirement','activity')
                    """;
                if (check.ExecuteScalar() is not 5L) throw Unavailable();
                initialized = true;
                return db;
            }
            catch { db.Dispose(); throw; }
        }
    }

    private T Transaction<T>(Func<SqliteTransaction, T> operation, bool write = false)
    {
        try
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: !write);
            var result = operation(tx);
            tx.Commit();
            return result;
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException
                                   or CryptographicException or JsonException)
        {
            throw Unavailable();
        }
    }

    private static SqliteCommand Command(SqliteTransaction tx, string text, params object?[] values)
    {
        var command = tx.Connection!.CreateCommand();
        command.Transaction = tx;
        command.CommandText = text;
        for (var i = 0; i < values.Length; i++)
            command.Parameters.AddWithValue("$" + i, values[i] ?? DBNull.Value);
        return command;
    }

    private static int Execute(SqliteTransaction tx, string text, params object?[] values)
    {
        using var cmd = Command(tx, text, values);
        return cmd.ExecuteNonQuery();
    }

    private static void Audit(SqliteTransaction tx, string scope, Identity actor, string action, Guid? client,
        long revision, string? subject = null) =>
        Execute(tx, "INSERT INTO activity VALUES(strftime('%Y-%m-%dT%H:%M:%fZ','now'),$0,$1,$2,$3,$4,$5)",
            scope, actor.Key, action, client?.ToString("N"), subject, revision);

    public void AuditDecision(Identity owner, DataverseEnvironment target, Guid client, string action,
        long revision, bool allowed)
    {
        if (action is not ("verify" or "open" or "metadata" or "classify" or "detail" or "admin"))
            throw StudioError.Invalid();
        Transaction(tx =>
        {
            Audit(tx, Scope(target), owner, allowed ? action + ".allow" : action + ".deny", client, revision);
            return true;
        }, write: true);
    }

    private Policy ReadPolicy(SqliteTransaction tx, string scope)
    {
        using var cmd = Command(tx, "SELECT payload FROM policy WHERE scope=$0", scope);
        var value = cmd.ExecuteScalar();
        if (value == null) return new(0, false, []);
        if (value is not byte[] payload) throw Unavailable();
        return JsonSerializer.Deserialize<Policy>(protection.CreateProtector("Studio.Policy.v1", scope)
            .Unprotect(payload)) ?? throw Unavailable();
    }

    private void SavePolicy(SqliteTransaction tx, string scope, Policy policy)
    {
        var payload = protection.CreateProtector("Studio.Policy.v1", scope)
            .Protect(JsonSerializer.SerializeToUtf8Bytes(policy with { Revision = checked(policy.Revision + 1) }));
        Execute(tx, "INSERT OR REPLACE INTO policy VALUES($0,$1)", scope, payload);
        // This index avoids decrypting unrelated customer metadata to render the picker. It is only a
        // prefilter. The protected policy remains authoritative on every read, including list operations.
        Execute(tx, "DELETE FROM assignment_index WHERE scope=$0", scope);
        foreach (var grant in policy.Grants.Where(g => g.Level != Deny))
            Execute(tx, "INSERT INTO assignment_index VALUES($0,$1,$2,$3)",
                $"{grant.TenantId:N}/{grant.ObjectId:N}", grant.Manager ? 1 : 0, scope, grant.ClientId.ToString("N"));
    }

    private static string Purpose(string scope, string client, string owner, string id, long revision) =>
        $"{scope}/{client}/{owner}/{id}/{revision}";

    private static string Purpose(ApplicationListing option, string owner) =>
        Purpose(Scope(option.Target), option.ClientId.ToString("N"), owner, option.Id.ToString("N"), option.Revision);

    private List<Entry> Entries(SqliteTransaction tx, string where, params object?[] values)
    {
        // The predicate is selected only at internal call sites and every value is a bound parameter.
        using var cmd = Command(tx, "SELECT id,scope,client,owner,revision,metadata,material,remote FROM application WHERE "
                                     + where, values);
        using var reader = cmd.ExecuteReader();
        List<Entry> result = [];
        while (reader.Read())
        {
            var owner = reader.GetString(3);
            var key = Purpose(reader.GetString(1), reader.GetString(2), owner, reader.GetString(0), reader.GetInt64(4));
            var listing = JsonSerializer.Deserialize<ApplicationListing>(
                protection.CreateProtector("Studio.Application.v1", key).Unprotect((byte[])reader[5]))
                ?? throw Unavailable();
            result.Add(new(listing, owner, (byte[])reader[6], reader.IsDBNull(7) ? null : reader.GetString(7)));
        }
        return result;
    }

    private static bool SamePerson(ApplicationGrant grant, Identity person) =>
        grant.TenantId == person.TenantId && grant.ObjectId == person.ObjectId;

    private static ApplicationAccess Evaluate(Policy policy, Identity person, Guid client, bool assigned)
    {
        if (client == Guid.Empty || person.TenantId == Guid.Empty || person.ObjectId == Guid.Empty)
            throw StudioError.Invalid();
        var grant = policy.Grants.SingleOrDefault(a => !a.Manager && SamePerson(a, person) && a.ClientId == client);
        var allowed = grant?.Level != Deny && (assigned ? grant != null : !policy.AssignedOnly);
        return new(allowed, allowed ? grant?.Level ?? "Detail" : "Metadata", policy.Revision);
    }

    public ApplicationAccess Check(Identity owner, Guid tenant, Guid org, Guid client, bool assigned) =>
        Transaction(tx => Evaluate(ReadPolicy(tx, Scope(tenant, org)), owner, client, assigned));

    // The owner can forget a credential even when policy no longer permits its use.
    public IReadOnlyList<ApplicationListing> Personal(Identity owner) =>
        Transaction(tx => Entries(tx, "owner=$0", owner.Key).Select(entry => entry.Listing).ToArray());

    public IReadOnlyList<ApplicationListing> List(Identity owner) => Transaction(tx =>
    {
        var policies = new Dictionary<string, Policy>();
        List<ApplicationListing> result = [];
        foreach (var entry in Entries(tx, """
            owner=$0 OR (owner=$1 AND (scope,client) IN
                (SELECT scope,client FROM assignment_index WHERE person=$0 AND manager=0))
            """, owner.Key, Shared))
        {
            var item = entry.Listing;
            var scope = Scope(item.Target);
            if (!policies.TryGetValue(scope, out var policy)) policies.Add(scope, policy = ReadPolicy(tx, scope));
            if (Evaluate(policy, owner, item.ClientId, item.Shared).Allowed) result.Add(item);
        }
        return result;
    });

    private Entry Authorized(SqliteTransaction tx, Identity owner, Guid id)
    {
        var entry = Entries(tx, "id=$0 AND (owner=$1 OR owner=$2)", id.ToString("N"), owner.Key, Shared)
            .SingleOrDefault() ?? throw Forbidden();
        var item = entry.Listing;
        if (!Evaluate(ReadPolicy(tx, Scope(item.Target)), owner, item.ClientId, item.Shared).Allowed) throw Forbidden();
        return entry;
    }

    public bool IsCurrent(Identity owner, Guid id, long version)
    {
        try { return Transaction(tx => Authorized(tx, owner, id).Listing.Revision == version); }
        catch (StudioError error) when (error.Status == 403) { return false; }
    }

    public IReadOnlyList<DataverseEnvironment> Managed(Identity owner) => Transaction(tx =>
        Entries(tx, """
            owner=$0 AND (scope,client) IN
                (SELECT scope,client FROM assignment_index WHERE person=$1 AND manager=1)
            """, Shared, owner.Key).Select(e => e.Listing)
            .Where(item => ReadPolicy(tx, Scope(item.Target)).Grants.Any(g =>
                g.Manager && SamePerson(g, owner) && g.ClientId == item.ClientId))
            .DistinctBy(item => Scope(item.Target)).Select(item => item.Target).ToArray());

    public ApplicationAdmin Describe(Identity owner, Guid tenant, Guid org, bool admin) => Transaction(tx =>
    {
        var scope = Scope(tenant, org);
        var policy = ReadPolicy(tx, scope);
        var clients = policy.Grants.Where(g => g.Manager && SamePerson(g, owner)).Select(g => g.ClientId).ToHashSet();
        if (!admin && clients.Count == 0) throw Forbidden();
        var apps = Entries(tx, "scope=$0 AND owner=$1", scope, Shared).Select(e => e.Listing)
            .Where(a => admin || clients.Contains(a.ClientId)).ToArray();
        var grants = policy.Grants.Where(g => g.Level != Deny && (admin || clients.Contains(g.ClientId))).ToArray();
        return new ApplicationAdmin(admin, policy.AssignedOnly, policy.Revision, apps, grants);
    });

    private static int Rank(string level) => level switch
    {
        "Metadata" => 1,
        "Classify" => 2,
        "Detail" => 3,
        _ => throw StudioError.Invalid()
    };

    public void Change(Identity owner, Guid tenant, Guid org, bool admin, ApplicationChange change)
    {
        var scope = Scope(tenant, org);
        Transaction(tx =>
        {
            var policy = ReadPolicy(tx, scope);
            var client = change.ClientId;
            var manager = policy.Grants.SingleOrDefault(g => g.Manager && g.ClientId == client && SamePerson(g, owner));
            if (!admin && (manager == null || change.Action is not ("grant" or "revoke"))) throw Forbidden();
            if (policy.Revision != change.Revision) throw StudioError.Changed();
            string? subject = null;
            if (change.Action == "policy")
            {
                if (change.AssignedOnly == null || client != null) throw StudioError.Invalid();
                policy = policy with { AssignedOnly = change.AssignedOnly.Value };
            }
            else
            {
                if (client is not Guid app || app == Guid.Empty) throw StudioError.Invalid();
                var entry = Entries(tx, "scope=$0 AND owner=$1 AND client=$2", scope, Shared, app.ToString("N"))
                    .SingleOrDefault() ?? throw StudioError.Changed();
                if (change.Action == "disable")
                {
                    Remove(tx, entry);
                    policy.Grants.RemoveAll(g => g.ClientId == app && g.Manager);
                    for (var i = 0; i < policy.Grants.Count; i++)
                        if (policy.Grants[i].ClientId == app)
                            policy.Grants[i] = policy.Grants[i] with { Level = Deny };
                }
                else
                {
                    if (change.Action is not ("grant" or "revoke" or "manager" or "unmanage") ||
                        change.TenantId is not Guid targetTenant || targetTenant == Guid.Empty ||
                        change.ObjectId is not Guid targetPerson || targetPerson == Guid.Empty)
                        throw StudioError.Invalid();
                    var assigning = change.Action is "grant" or "manager";
                    var level = change.Level ?? "Metadata";
                    var grant = new ApplicationGrant(targetTenant, targetPerson, app, level,
                        change.Action is "manager" or "unmanage");
                    if (!admin && SamePerson(grant, owner)) throw Forbidden();
                    subject = $"{targetTenant:N}/{targetPerson:N}";
                    var prior = policy.Grants.SingleOrDefault(g => g.TenantId == targetTenant &&
                        g.ObjectId == targetPerson && g.ClientId == app && g.Manager == grant.Manager);
                    if (assigning && Rank(level) > (admin ? 3 : Rank(manager!.Level))) throw Forbidden();
                    if (!admin && prior != null && (prior.Level == Deny || Rank(prior.Level) > Rank(manager!.Level)))
                        throw Forbidden();
                    if (!assigning && prior == null) throw StudioError.Changed();
                    if (prior != null) policy.Grants.Remove(prior);
                    if (assigning) policy.Grants.Add(grant);
                    else if (change.Action == "revoke") policy.Grants.Add(grant with { Level = Deny });
                }
            }
            SavePolicy(tx, scope, policy);
            Audit(tx, scope, owner, change.Action, client, policy.Revision + 1, subject);
            return true;
        }, write: true);
    }
}
