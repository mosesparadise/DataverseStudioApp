using System.Text.Json;
using System.Text.Json.Serialization;
using Studio.Dataverse;

namespace Studio.Identity;

// Whitelist public fields. Never serialize a parsed connection string, credential, token, or session.
internal sealed class EnvironmentStore(string directory)
{
    private sealed record Settings(string Origin, Guid TenantId, Guid OrganizationId,
        Guid PublicClientId, Guid ApplicationId, string? DisplayName, string AccessLevel);

    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 2,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    internal string FilePath { get; } = Path.Combine(directory, "environment.json");

    private static DesktopProfile Validate(Settings saved)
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

    // A temporary connection never touches this store. Replacing the target retires the old
    // application's protected credential so a later connection cannot revive it accidentally.
    internal void Replace(DesktopProfile? previous, DesktopProfile? next)
    {
        var slot = CredentialStore.EnvironmentSlot(directory);
        var retire = previous == null || previous.ApplicationId == Guid.Empty || previous.StorageKey != next?.StorageKey;
        if (next == null)
        {
            if (File.Exists(slot)) File.Delete(slot);
            File.Delete(FilePath);
            return;
        }

        var settings = new Settings(next.Origin.GetLeftPart(UriPartial.Authority), next.TenantId,
            next.OrganizationId, next.PublicClientId, next.ApplicationId, next.DisplayName, next.AccessLevel);
        Validate(settings);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, Json);
        Directory.CreateDirectory(directory);
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var backup = temporary + ".previous";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            if (!retire || !File.Exists(slot))
            {
                File.Move(temporary, FilePath, overwrite: true);
                return;
            }

            // Preserve the previous credential if Windows refuses to replace the settings.
            // Roll back the public settings if it instead refuses credential deletion.
            var replacing = File.Exists(FilePath);
            if (replacing) File.Replace(temporary, FilePath, backup);
            else File.Move(temporary, FilePath);
            try { File.Delete(slot); }
            catch
            {
                if (replacing) File.Move(backup, FilePath, overwrite: true);
                else File.Delete(FilePath);
                throw;
            }
            if (replacing) File.Delete(backup);
        }
        finally { File.Delete(temporary); }
    }
}
