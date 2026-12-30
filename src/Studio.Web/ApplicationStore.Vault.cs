using System.Security.Cryptography;
using System.Text.Json;
using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.AspNetCore.DataProtection;

namespace Studio.Web;

// This is Studio's private credential store. A customer signing key is a separate, authorized capability.
internal interface IApplicationVault
{
    string Id { get; }
    Task<string> PutAsync(string name, byte[] data, CancellationToken ct);
    Task<byte[]> GetAsync(string name, string version, CancellationToken ct);
    Task DeleteAsync(string name, CancellationToken ct);
}

internal sealed class ApplicationVault(string id, SecretClient client) : IApplicationVault
{
    public string Id => id;

    public static IApplicationVault? Create(IConfiguration config)
    {
        var url = config["Studio:Applications:VaultUri"];
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.PathAndQuery != "/" ||
            uri.Fragment.Length != 0 || !uri.Host.EndsWith(".vault.azure.net", StringComparison.Ordinal) ||
            uri.Host.Count(c => c == '.') != 3 || uri.Host.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.')))
            return null;
        var identity = ManagedIdentityId.SystemAssigned;
        if (config["Studio:Applications:ManagedIdentityClientId"] is { Length: > 0 } clientId)
        {
            if (!Guid.TryParse(clientId, out var userId) || userId == Guid.Empty) return null;
            identity = ManagedIdentityId.FromUserAssignedClientId(userId.ToString());
        }
        var options = new SecretClientOptions();
        options.Diagnostics.IsLoggingContentEnabled = false;
        options.Retry.MaxRetries = 1;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(8);
        return new ApplicationVault(uri.Host, new SecretClient(uri, new ManagedIdentityCredential(identity), options));
    }

    public async Task<string> PutAsync(string name, byte[] data, CancellationToken ct) =>
        (await client.SetSecretAsync(name, Convert.ToBase64String(data), ct)).Value.Properties.Version;

    public async Task<byte[]> GetAsync(string name, string version, CancellationToken ct) =>
        Convert.FromBase64String((await client.GetSecretAsync(name, version, ct)).Value.Value);

    public async Task DeleteAsync(string name, CancellationToken ct)
    {
        try { await client.StartDeleteSecretAsync(name, ct); }
        catch (RequestFailedException ex) when (ex.Status == 404 && ex.ErrorCode == "SecretNotFound") { }
    }
}

internal sealed partial class ApplicationStore
{
    private sealed record Pointer(string Vault, string Name, string Version);
    private IDataProtector Reference(ApplicationListing item, string key) =>
        protection.CreateProtector("Studio.VaultReference.v1", Purpose(item, key));

    private Pointer ReadPointer(Entry entry)
    {
        var pointer = JsonSerializer.Deserialize<Pointer>(
            Reference(entry.Listing, entry.Owner).Unprotect(entry.Data)) ?? throw NoVault();
        if (pointer.Name != entry.RemoteKey || string.IsNullOrEmpty(pointer.Version)) throw NoVault();
        return pointer;
    }

    private async Task<(byte[] Data, string Name)> UploadAsync(ApplicationListing item, string key,
        byte[] data, CancellationToken ct)
    {
        // Base64 expansion must fit one Key Vault secret. Never split credentials across partial uploads.
        if (data.Length > 18_750) throw new StudioError(413, "application_size",
            "The protected credential exceeds the vault size limit. Use a smaller certificate or a signer.");
        var name = $"dvs-{Guid.NewGuid():N}";
        // Reserve a short lease before upload. Only Commit can release it. A crash before publication
        // leaves a durable retirement record and cannot strand a permanently active credential.
        Transaction(tx => Execute(tx, "INSERT INTO retirement VALUES($0,$1,unixepoch()+900)", name, vault!.Id),
            write: true);
        try
        {
            var version = await vault!.PutAsync(name, data, ct);
            if (string.IsNullOrWhiteSpace(version)) throw NoVault();
            var pointer = new Pointer(vault.Id, name, version);
            return (Reference(item, key).Protect(JsonSerializer.SerializeToUtf8Bytes(pointer)), name);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { throw NoVault(); }
    }

    private async Task<byte[]> DownloadAsync(Entry entry, CancellationToken ct)
    {
        try
        {
            var pointer = ReadPointer(entry);
            if (vault!.Id != pointer.Vault) throw NoVault();
            return await vault.GetAsync(pointer.Name, pointer.Version, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { throw NoVault(); }
    }

    internal ValueTask DiscardAsync(string name)
    {
        try
        {
            Transaction(tx => Execute(tx, "UPDATE retirement SET [after]=0 WHERE name=$0 AND vault=$1",
                name, vault!.Id), write: true);
        }
        catch (StudioError) { /* The durable lease expires independently. */ }
        return ValueTask.CompletedTask;
    }

    internal async Task RetireAsync(CancellationToken ct)
    {
        if (vault == null) return;
        var pending = Transaction(tx =>
        {
            using var cmd = Command(tx, """
                SELECT name FROM retirement WHERE vault=$0 AND [after]<=unixepoch()
                AND NOT EXISTS (SELECT 1 FROM application WHERE remote=retirement.name)
                ORDER BY [after] LIMIT 32
                """, vault.Id);
            using var reader = cmd.ExecuteReader();
            var names = new List<string>();
            while (reader.Read()) names.Add(reader.GetString(0));
            return names;
        });
        foreach (var name in pending)
        {
            if (!name.StartsWith("dvs-", StringComparison.Ordinal) || !Guid.TryParseExact(name.AsSpan(4), "N", out _))
                continue;
            try
            {
                await vault.DeleteAsync(name, ct);
                Transaction(tx => Execute(tx, "DELETE FROM retirement WHERE name=$0 AND vault=$1",
                    name, vault.Id), write: true);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { /* Retry the idempotent operation on the next pass. */ }
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (vault == null) return;
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RetireAsync(stoppingToken); }
            catch (StudioError) { /* A store outage must not lose deletion work or stop the host. */ }
        }
    }
}
