using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed record Identity(Guid TenantId, Guid ObjectId, string Name)
{
    public string Key => $"{TenantId:N}/{ObjectId:N}";
}

internal sealed record SavedCard(Guid Id, DataverseEnvironment Target, Identity Account, Guid UserId, Guid Revision,
    string Method = "microsoft", Guid? CredentialId = null, bool? PersonalCredentialHistory = null)
{
    public bool Matches(DataverseEnvironment other) =>
        Target.TenantId == other.TenantId && Target.OrganizationId == other.OrganizationId &&
        Target.ResourceOrigin == other.ResourceOrigin && Target.ApiOrigin == other.ApiOrigin &&
        string.Equals(Target.EnvironmentId, other.EnvironmentId, StringComparison.OrdinalIgnoreCase);
}

// Single-server development store. Caller serializes mutations with session revocation.
// The key is an index only. Per-owner Data Protection purposes prevent swapping files.
internal sealed class EnvironmentCards(IDataProtectionProvider provider, IConfiguration config)
{
    private readonly string directory = config["Studio:CardDirectory"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DataverseStudio", "cards");

    private string FileFor(Identity owner) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(owner.Key))) + ".cards");

    private IDataProtector Protector(Identity owner) =>
        provider.CreateProtector("DataverseStudio.Cards.v1", owner.Key);

    public List<SavedCard> Read(Identity owner)
    {
        var path = FileFor(owner);
        if (!File.Exists(path)) return [];
        return JsonSerializer.Deserialize<List<SavedCard>>(Protector(owner).Unprotect(File.ReadAllBytes(path)))
               ?? throw new InvalidDataException();
    }

    public SavedCard Get(Identity owner, Guid id) => Read(owner).SingleOrDefault(entry => entry.Id == id)
        ?? throw new StudioError(404, "environment_missing", "This environment is no longer saved.");

    public SavedCard Save(Identity owner, Identity account, VerifiedEnvironment verified, SavedCard? expected,
        string method = "microsoft", Guid? credentialId = null)
    {
        var cards = Read(owner);
        var target = verified.Environment;
        var current = cards.SingleOrDefault(c => c.Target.TenantId == target.TenantId &&
                                                 c.Target.OrganizationId == target.OrganizationId);
        if (current?.Revision != expected?.Revision || current != null && !current.Matches(target))
            throw StudioError.Changed();
        // Switching to Microsoft replaces the preferred identity, but personal credentials may still exist.
        // A missing flag on a pre-upgrade card means its history is unknown.
        bool? history = current == null ? false : current.PersonalCredentialHistory;
        if ((method == "direct" && credentialId != null) || current is { Method: "direct", CredentialId: not null })
            history = true;
        var card = new SavedCard(current?.Id ?? Guid.NewGuid(), target, account, verified.UserId, Guid.NewGuid(),
            method, credentialId, history);
        if (current != null) cards.Remove(current);
        cards.Insert(0, card);
        Write(owner, cards);
        return card;
    }

    // Called inside the card mutation lock if the paired credential transaction could not commit.
    public void Restore(Identity owner, SavedCard written, SavedCard? previous)
    {
        var entries = Read(owner);
        if (entries.RemoveAll(c => c.Id == written.Id && c.Revision == written.Revision) != 1)
            throw StudioError.Changed();
        if (previous != null) entries.Insert(0, previous);
        Write(owner, entries);
    }

    public void Forget(Identity owner, Guid id)
    {
        var cards = Read(owner);
        if (cards.RemoveAll(c => c.Id == id) != 1) throw StudioError.Changed();
        Write(owner, cards);
    }

    private void Write(Identity owner, List<SavedCard> cards)
    {
        Directory.CreateDirectory(directory);
        var path = FileFor(owner);
        if (cards.Count == 0) { File.Delete(path); return; }
        var staging = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(staging, Protector(owner).Protect(JsonSerializer.SerializeToUtf8Bytes(cards)));
            File.Move(staging, path, overwrite: true);
        }
        finally { File.Delete(staging); }
    }
}
