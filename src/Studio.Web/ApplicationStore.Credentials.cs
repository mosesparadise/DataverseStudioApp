using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed partial class ApplicationStore
{
    private readonly bool local;
    private readonly IApplicationVault? vault;
    public bool StorageAvailable => local || vault != null;

    private static StudioError NoVault() => new(503, "application_vault",
        "The protected credential store is unavailable. Try again or contact the administrator.");

    private static void Validate(ApplicationCredential value)
    {
        // The PFX loader must already have removed the original password and normalized the private key.
        if (value.Password != null || !(value.Kind switch
            {
                "secret" => value.Pfx == null && value.Reference == null && !string.IsNullOrEmpty(value.Secret),
                "pfx" => value.Secret == null && value.Reference == null && value.Pfx is { Length: > 0 },
                "installed" or "vault" => value.Secret == null && value.Pfx == null &&
                                           !string.IsNullOrWhiteSpace(value.Reference),
                _ => false
            })) throw StudioError.Invalid();
    }

    private IDataProtector Material(ApplicationListing listing, string key) =>
        protection.CreateProtector("Studio.ApplicationMaterial.v1", Purpose(listing, key));

    private Entry? Existing(SqliteTransaction tx, string scope, Guid client, string key) =>
        Entries(tx, "scope=$0 AND client=$1 AND owner=$2", scope, client.ToString("N"), key).SingleOrDefault();

    private void RequireCurrent(SqliteTransaction tx, string scope, Identity owner, Guid client, bool shared,
        long expected)
    {
        var policy = ReadPolicy(tx, scope);
        if (policy.Revision != expected) throw StudioError.Changed();
        if (!shared && !Evaluate(policy, owner, client, false).Allowed) throw Forbidden();
    }

    // The caller supplies an independently verified Dataverse target. Shared saves additionally require
    // fresh human administrator proof in the session layer. An application credential cannot grant that proof.
    public async Task<ApplicationStage> StageAsync(Identity owner, VerifiedEnvironment verified, Guid client,
        string name, ApplicationCredential credential, bool shared, long revision, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!StorageAvailable) throw NoVault();
        if (verified.UserId == Guid.Empty || client == Guid.Empty || owner.TenantId == Guid.Empty ||
            owner.ObjectId == Guid.Empty || string.IsNullOrWhiteSpace(name) || name.Length > 128 ||
            name.Any(char.IsControl)) throw StudioError.Invalid();
        Validate(credential);
        var scope = Scope(verified.Environment);
        var key = shared ? Shared : owner.Key;
        var listing = Transaction(tx =>
        {
            RequireCurrent(tx, scope, owner, client, shared, revision);
            var prior = Existing(tx, scope, client, key)?.Listing;
            if (prior != null && (prior.UserId != verified.UserId ||
                prior.Target.ResourceOrigin != verified.Environment.ResourceOrigin ||
                prior.Target.ApiOrigin != verified.Environment.ApiOrigin ||
                !string.Equals(prior.Target.EnvironmentId, verified.Environment.EnvironmentId,
                    StringComparison.OrdinalIgnoreCase))) throw StudioError.Changed();
            return new ApplicationListing(prior?.Id ?? Guid.NewGuid(), verified.Environment, client,
                verified.UserId, name.Trim(), credential.Kind, shared, checked((prior?.Revision ?? 0) + 1));
        });
        byte[] data;
        var serialized = JsonSerializer.SerializeToUtf8Bytes(credential);
        try { data = Material(listing, key).Protect(serialized); }
        catch (CryptographicException) { throw Unavailable(); }
        finally { CryptographicOperations.ZeroMemory(serialized); }

        if (local) return new(this, owner, listing, revision, data, null);
        try
        {
            var (pointer, remote) = await UploadAsync(listing, key, data, ct);
            return new(this, owner, listing, revision, pointer, remote);
        }
        finally { CryptographicOperations.ZeroMemory(data); }
    }

    public Guid Commit(ApplicationStage stage)
    {
        lock (stage)
        {
            if (stage.Store != this || stage.IsDisposed || stage.Published) throw StudioError.Changed();
            var item = stage.Listing;
            var key = item.Shared ? Shared : stage.Owner.Key;
            var scope = Scope(item.Target);
            Transaction(tx =>
            {
                RequireCurrent(tx, scope, stage.Owner, item.ClientId, item.Shared, stage.ExpectedPolicy);
                var previous = Existing(tx, scope, item.ClientId, key);
                if ((previous?.Listing.Revision ?? 0) != item.Revision - 1 ||
                    previous != null && previous.Listing.Id != item.Id) throw StudioError.Changed();

                if (stage.RemoteKey != null && Execute(tx,
                    "DELETE FROM retirement WHERE name=$0 AND vault=$1 AND [after]>unixepoch()",
                    stage.RemoteKey, vault!.Id) != 1) throw StudioError.Changed();
                if (previous != null) Remove(tx, previous);
                var metadata = protection.CreateProtector("Studio.Application.v1", Purpose(item, key))
                    .Protect(JsonSerializer.SerializeToUtf8Bytes(item));
                Execute(tx, "INSERT INTO application VALUES($0,$1,$2,$3,$4,$5,$6,$7)",
                    item.Id.ToString("N"), scope, item.ClientId.ToString("N"), key, item.Revision,
                    metadata, stage.ProtectedData, stage.RemoteKey);
                if (item.Shared) SavePolicy(tx, scope, ReadPolicy(tx, scope));
                Audit(tx, scope, stage.Owner, item.Shared
                    ? previous == null ? "enroll" : "rotate" : "remember", item.ClientId,
                    item.Shared ? stage.ExpectedPolicy + 1 : item.Revision);
                return true;
            }, write: true);
            stage.Published = true;
            return item.Id;
        }
    }

    public async Task<Guid> SaveAsync(Identity owner, VerifiedEnvironment verified, Guid client, string name,
        ApplicationCredential credential, bool shared, long revision, CancellationToken ct)
    {
        await using var stage = await StageAsync(owner, verified, client, name, credential, shared, revision, ct);
        ct.ThrowIfCancellationRequested();
        return Commit(stage);
    }

    public async Task<ApplicationCredential> ResolveAsync(Identity owner, Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var entry = Transaction(tx => Authorized(tx, owner, id));
        if (!StorageAvailable || local != (entry.RemoteKey == null)) throw NoVault();
        var item = entry.Listing;
        var data = local ? entry.Data : await DownloadAsync(entry, ct);
        ApplicationCredential? credential = null;
        try
        {
            var buffer = Material(item, entry.Owner).Unprotect(data);
            try { credential = JsonSerializer.Deserialize<ApplicationCredential>(buffer) ?? throw Unavailable(); }
            finally { CryptographicOperations.ZeroMemory(buffer); }
            Validate(credential);
            ct.ThrowIfCancellationRequested();
            if (credential.Kind != item.Kind || !IsCurrent(owner, id, item.Revision)) throw StudioError.Changed();
            var result = credential;
            credential = null;
            return result;
        }
        catch (Exception error) when (error is CryptographicException or JsonException) { throw Unavailable(); }
        finally
        {
            credential?.ClearBytes();
            CryptographicOperations.ZeroMemory(data);
        }
    }

    private void Remove(SqliteTransaction tx, Entry entry)
    {
        if (entry.RemoteKey != null)
        {
            var pointer = ReadPointer(entry);
            Execute(tx, "INSERT INTO retirement VALUES($0,$1,0)", pointer.Name, pointer.Vault);
        }
        Execute(tx, "DELETE FROM application WHERE id=$0", entry.Listing.Id.ToString("N"));
    }

    public Task ForgetAsync(Identity owner, Guid id, CancellationToken ct)
    {
        ForgetMatching(owner, id, null, ct);
        return Task.CompletedTask;
    }

    public Task ForgetEnvironmentAsync(Identity owner, Guid tenant, Guid org, CancellationToken ct)
    {
        ForgetMatching(owner, null, Scope(tenant, org), ct);
        return Task.CompletedTask;
    }

    public void ForgetEnvironment(Identity owner, Guid tenant, Guid org) =>
        ForgetMatching(owner, null, Scope(tenant, org), CancellationToken.None);

    private void ForgetMatching(Identity owner, Guid? id, string? scope, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Transaction(tx =>
        {
            var matches = id.HasValue
                ? Entries(tx, "owner=$0 AND id=$1", owner.Key, id.Value.ToString("N"))
                : Entries(tx, "owner=$0 AND scope=$1", owner.Key, scope);
            if (id.HasValue && matches.Count == 0) throw Forbidden();
            foreach (var entry in matches)
            {
                Remove(tx, entry);
                Audit(tx, Scope(entry.Listing.Target), owner, "forget", entry.Listing.ClientId, entry.Listing.Revision);
            }
            return true;
        }, write: true);
    }
}
