using System.Text.Json;
using System.Text.Json.Serialization;
using Studio.Dataverse;

namespace Studio.Identity;

// Read the original host-local slot for migration. Only whitelisted public fields
// can become a verified profile in the shared catalog.
internal sealed class EnvironmentStore(string directory)
{
    internal sealed record Settings(string Origin, Guid TenantId, Guid OrganizationId,
        Guid PublicClientId, Guid ApplicationId, string? DisplayName, string AccessLevel)
    {
        internal static Settings From(DesktopProfile profile) => new(
            profile.Origin.GetLeftPart(UriPartial.Authority), profile.TenantId, profile.OrganizationId,
            profile.PublicClientId, profile.ApplicationId, profile.DisplayName, profile.AccessLevel);
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 2,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    internal string FilePath { get; } = Path.Combine(directory, "environment.json");

    internal static DesktopProfile Validate(Settings saved)
    {
        if (saved.TenantId == Guid.Empty || saved.OrganizationId == Guid.Empty ||
            (saved.PublicClientId == Guid.Empty) == (saved.ApplicationId == Guid.Empty) ||
            saved.AccessLevel is not ("Metadata" or "Classify" or "Detail") ||
            saved.DisplayName is { } name && (name.Length is 0 or > 80 || name != name.Trim() ||
                name.Any(c => c is ';' or '=' || char.IsControl(c) ||
                    char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format)))
            throw new InvalidDataException();
        return new DesktopProfile(DataverseTransport.ValidateOrigin(saved.Origin),
            saved.TenantId, saved.OrganizationId, saved.PublicClientId, saved.ApplicationId)
            { DisplayName = saved.DisplayName, AccessLevel = saved.AccessLevel };
    }

    internal DesktopProfile? Load()
    {
        try
        {
            using var input = File.OpenRead(FilePath);
            if (input.Length is <= 0 or > 4096) return null;
            var bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            return Validate(JsonSerializer.Deserialize<Settings>(bytes, Json) ?? throw new InvalidDataException());
        }
        catch (Exception e) when (e is JsonException or DataverseException or InvalidDataException
            or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    internal void Remove()
    {
        var slot = CredentialStore.EnvironmentSlot(directory);
        if (File.Exists(slot)) File.Delete(slot);
        File.Delete(FilePath);
    }
}
