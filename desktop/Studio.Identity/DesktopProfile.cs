using System.Text;
using System.Text.Json;
using Studio.Dataverse;

namespace Studio.Identity;

// Only trusted native setup, verified saved settings or an explicit managed deployment chooses a target.
internal sealed record DesktopProfile(
    Uri Origin, Guid TenantId, Guid OrganizationId, Guid PublicClientId, Guid ApplicationId)
{
    internal string? DisplayName { get; init; }
    internal string AccessLevel { get; init; } = "Metadata";

    // Only a confirmed native choice for the current connection can carry "Unmasked".
    // The catalog, saved sign-in and managed settings never accept that level.
    internal DesktopProfile WithoutSessionAccess() =>
        AccessLevel == "Unmasked" ? this with { AccessLevel = "Detail" } : this;

    private static readonly Dictionary<string, string> MicrosoftPins = new(StringComparer.Ordinal)
    {
        ["Origin"] = "STUDIO_DATAVERSE_ORIGIN",
        ["TenantId"] = "STUDIO_DATAVERSE_TENANT_ID",
        ["OrganizationId"] = "STUDIO_DATAVERSE_ORGANIZATION_ID",
        ["PublicClientId"] = "STUDIO_DESKTOP_CLIENT_ID"
    };

    internal static DesktopProfile? ReadManaged(Func<string, string?> value)
    {
        var target = Read(value);
        var level = value("STUDIO_DATAVERSE_LEVEL");
        return target == null || target.PublicClientId == Guid.Empty && target.ApplicationId == Guid.Empty
            ? null : target with { AccessLevel = level is "Classify" or "Detail" ? level : "Metadata" };
    }

    internal static DesktopProfile? Load(string dataDirectory, Func<string, string?> value)
    {
        // A partial or invalid override must never silently select another tenant from disk.
        var pins = MicrosoftPins.Values.Append("STUDIO_DATAVERSE_APPLICATION_ID").ToDictionary(k => k, value);
        if (pins.Values.Any(v => v != null))
        {
            return ReadManaged(value);
        }

        try
        {
            using var file = File.OpenRead(Path.Combine(dataDirectory, "microsoft.json"));
            if (file.Length is <= 0 or > 4096) return null;
            byte[] bytes = new byte[file.Length];
            file.ReadExactly(bytes);
            var start = bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? 3 : 0;
            using var json = JsonDocument.Parse(bytes.AsMemory(start), new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                MaxDepth = 1
            });
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var field in json.RootElement.EnumerateObject())
            {
                if (!MicrosoftPins.TryGetValue(field.Name, out var pin) ||
                    field.Value.ValueKind != JsonValueKind.String ||
                    field.Value.GetString() is not { Length: > 0 } text || text != text.Trim()) return null;
                pins[pin] = text;
            }
            if (MicrosoftPins.Values.Any(k => pins[k] == null)) return null;
            var profile = Read(k => pins[k]);
            return profile != null && profile.PublicClientId != Guid.Empty
                ? ReadDisplaySettings(dataDirectory, profile) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    // An optional local display preference cannot select an organization, enable an application
    // credential, or carry detail access over to a different Microsoft registration.
    private static DesktopProfile ReadDisplaySettings(string directory, DesktopProfile target)
    {
        try
        {
            using var file = File.OpenRead(Path.Combine(directory, "display.json"));
            if (file.Length is <= 0 or > 4096) return target;
            byte[] data = new byte[file.Length];
            file.ReadExactly(data);
            using var json = JsonDocument.Parse(data, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 1 });
            var fields = json.RootElement;
            if (fields.ValueKind != JsonValueKind.Object || fields.EnumerateObject().Count() != 6 ||
                !fields.TryGetProperty("TenantId", out var tenant) || !tenant.TryGetGuid(out var tid) || tid != target.TenantId ||
                !fields.TryGetProperty("OrganizationId", out var org) || !org.TryGetGuid(out var oid) || oid != target.OrganizationId ||
                !fields.TryGetProperty("PublicClientId", out var app) || !app.TryGetGuid(out var aid) || aid != target.PublicClientId ||
                !fields.TryGetProperty("Origin", out var origin) || origin.GetString() != target.Origin.GetLeftPart(UriPartial.Authority) ||
                !fields.TryGetProperty("AccessLevel", out var level) || level.GetString() is not ("Detail" or "Classify" or "Metadata") ||
                !fields.TryGetProperty("DisplayName", out var name) || name.GetString() is not { Length: > 0 and <= 80 } label ||
                label.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format))
                return target;
            return target with { DisplayName = label, AccessLevel = level.GetString()! };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return target;
        }
    }

    internal static DesktopProfile? Read(Func<string, string?> value)
    {
        Guid Id(string name) => Guid.TryParseExact(value(name), "D", out var id) ? id : Guid.Empty;
        var tenant = Id("STUDIO_DATAVERSE_TENANT_ID");
        var organization = Id("STUDIO_DATAVERSE_ORGANIZATION_ID");
        var desktop = Id("STUDIO_DESKTOP_CLIENT_ID");
        var application = Id("STUDIO_DATAVERSE_APPLICATION_ID");
        if (tenant == Guid.Empty || organization == Guid.Empty ||
            (desktop != Guid.Empty && desktop == application)) return null;
        try
        {
            var origin = DataverseTransport.ValidateOrigin(value("STUDIO_DATAVERSE_ORIGIN") ?? "");
            return new(origin, tenant, organization, desktop, application);
        }
        catch (DataverseException) { return null; }
    }

    public string StorageKey => $"live|{TenantId:D}|{OrganizationId:D}|{Origin.AbsoluteUri}|{ApplicationId:D}";

    public void Check(VerifiedEnvironment identity, Guid? expectedUser)
    {
        var target = identity.Environment;
        if (target.OrganizationId != OrganizationId || target.TenantId != TenantId ||
            target.ResourceOrigin != Origin || identity.UserId == Guid.Empty ||
            (expectedUser != null && identity.UserId != expectedUser))
            throw new InvalidOperationException("The environment or connecting identity changed. Reconnect was stopped.");
    }
}
