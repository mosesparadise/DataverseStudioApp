using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Studio.Dataverse;

namespace Studio.Identity;

// Shared by the native discovery, manual setup and reconnect prompts only.
// The connection-string parser and persisted environment format have no way to opt in.
internal static class NativeTraceAccess
{
    private static readonly (string Level, string Caption)[] Options =
    [
        ("Metadata", "Metadata only"),
        ("Classify", "Metadata and exception status"),
        ("Detail", "Masked trace messages and exception details"),
        ("Unmasked", "Unmasked trace messages and exception details (this session only)")
    ];

    internal static string[] Captions => Options.Select(option => option.Caption).ToArray();
    internal static int Index(string level) => Array.FindIndex(Options, option => option.Level == level);
    internal static string Level(int index) =>
        index >= 0 && index < Options.Length ? Options[index].Level : "Metadata";
}

// Ephemeral, native-only input. Persist only the verified target fields, never this object.
internal sealed class ConnectionInput : IDisposable
{
    internal const int MaxLength = 16384;
    internal required Uri Origin { get; init; }
    internal Guid? TenantId { get; init; }
    internal Guid? OrganizationId { get; init; }
    internal required Guid ClientId { get; init; }
    internal required string Method { get; init; }
    internal string? DisplayName { get; init; }
    internal string AccessLevel { get; init; } = "Metadata";
    internal bool RememberEnvironment { get; init; } = true;
    internal bool RememberSignIn { get; set; }
    internal DesktopCredential? Credential { get; init; }
    public void Dispose() => Credential?.Dispose();
    public override string ToString() => "Native Dataverse connection";

    private static InvalidOperationException Invalid() =>
        new("Check the connection string. Use one line and quote values containing semicolons.");

    // The BCL handles escaped quotes and semicolons. Observe each assignment before the
    // default builder can collapse repeated keys. Reject missing values as well as aliases.
    private sealed class Fields : DbConnectionStringBuilder
    {
        [AllowNull]
        public override object this[string keyword]
        {
            get => base[keyword];
            set
            {
                var key = keyword.ToUpperInvariant() switch
                {
                    "URL" or "SERVICEURI" or "SERVICE URI" or "SERVER" => "url",
                    "AUTHTYPE" or "AUTHENTICATIONTYPE" => "auth",
                    "CLIENTID" or "APPID" or "APPLICATIONID" or "CLIENT ID" => "client",
                    "CLIENTSECRET" or "SECRET" => "secret",
                    "THUMBPRINT" or "CERTTHUMBPRINT" or "CERTIFICATETHUMBPRINT" => "thumbprint",
                    "STORENAME" or "CERTIFICATESTORENAME" => "store",
                    "TENANTID" or "TENANT ID" or "TENANT" or "DIRECTORYID" => "tenant",
                    "ORGANIZATIONID" or "ORGANIZATION ID" or "ORGID" => "organization",
                    "REDIRECTURI" or "REPLYURL" => "redirect",
                    "LOGINPROMPT" => "prompt",
                    "REQUIRENEWINSTANCE" => "new",
                    "USERNAME" or "USER NAME" or "USERID" or "USER ID" or "PASSWORD" or "PWD" or "ACCESSTOKEN" =>
                        throw new InvalidOperationException("Remove user names, passwords and tokens. Choose Microsoft sign-in instead."),
                    _ => throw new InvalidOperationException("Unsupported connection setting. Use an environment URL and client ID, or check the supported keys.")
                };
                if (ContainsKey(key)) throw new InvalidOperationException("Each connection setting must appear only once, including aliases.");
                if (value is not string text || string.IsNullOrWhiteSpace(text)) throw Invalid();
                base[key] = text;
            }
        }
        public override bool Remove(string keyword) => throw Invalid();
        internal string? Value(string key) => TryGetValue(key, out var value) ? (string)value : null;
    }

    internal static ConnectionInput Parse(string input) => Parse(input, null, null, null, "Metadata", true);

    internal static bool IsSetupMethod(string? method) =>
        method is "microsoft" or "browser" or "secret" or "installed" or "pfx";

    // Guided sign-in takes structured public fields only. No connection-string
    // syntax, password, tenant URL or other credential is accepted in these boxes.
    internal static ConnectionInput FromFields(string url, string client, string method, string tenant,
        string label, string access, bool remember)
    {
        if (!IsSetupMethod(method)) throw new InvalidOperationException("Choose a sign-in method.");
        if (!url.TrimStart().StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            url.Length > 512 || url.Any(char.IsControl))
            throw new InvalidOperationException("Enter only the HTTPS environment URL, such as https://contoso.crm.dynamics.com.");
        var fields = new Fields { ["url"] = url.Trim() };
        if (!string.IsNullOrWhiteSpace(tenant)) fields["tenant"] = tenant.Trim();
        try { return Build(fields, client.Trim(), method, label, access, remember); }
        catch (DataverseException)
        {
            throw new InvalidOperationException("Enter the HTTPS environment URL without a path, query or fragment.");
        }
    }

    internal static ConnectionInput Parse(string input, string? separateClient, string? selectedMethod,
        string? label, string access, bool remember)
    {
        if (string.IsNullOrWhiteSpace(input) || input.Length > MaxLength ||
            input.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format))
            throw Invalid();
        var fields = new Fields();
        try
        {
            if (input.TrimStart().StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                fields["url"] = input.Trim();
            else
                fields.ConnectionString = input;
            return Build(fields, separateClient?.Trim(), selectedMethod, label, access, remember);
        }
        catch (DataverseException)
        {
            throw new InvalidOperationException("Enter a supported HTTPS Dataverse environment URL without a path, query or fragment.");
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException)
        {
            // A parser error can contain input fragments. Do not propagate it as an inner exception.
            throw Invalid();
        }
        finally { fields.Clear(); }
    }

    private static ConnectionInput Build(Fields fields, string? separateClient, string? selectedMethod,
        string? label, string access, bool remember)
    {
        var origin = DataverseTransport.ValidateOrigin(fields.Value("url") ?? "");
        if (!string.IsNullOrEmpty(separateClient) && fields.ContainsKey("client"))
            throw new InvalidOperationException("Supply the client ID in one place only.");
        var client = Id(fields.Value("client") ?? separateClient) ??
            throw new InvalidOperationException("Enter the client ID of your desktop registration or application.");
        var tenant = Id(fields.Value("tenant"));
        var organization = Id(fields.Value("organization"));
        var secret = fields.Value("secret");
        var thumbprint = fields.Value("thumbprint");
        var method = fields.Value("auth")?.ToUpperInvariant() switch
        {
            "OAUTH" => selectedMethod == "browser" ? "browser" : "microsoft",
            "BROWSER" => "browser",
            "CLIENTSECRET" => "secret",
            "CERTIFICATE" => "installed",
            "PFX" => "pfx",
            null => selectedMethod ?? (secret != null ? "secret" : thumbprint != null ? "installed" : "microsoft"),
            _ => throw new InvalidOperationException("Use OAuth, ClientSecret or Certificate authentication.")
        };
        if (fields.Value("new") is string fresh && !bool.TryParse(fresh, out _)) throw Invalid();
        if (fields.Value("redirect") is string redirect)
        {
            if (method is "microsoft" or "browser" &&
                (redirect.Equals("http://localhost", StringComparison.OrdinalIgnoreCase) ||
                 redirect.Equals("http://localhost/", StringComparison.OrdinalIgnoreCase)))
                method = "browser";
            else if (method != "microsoft" ||
                !redirect.Equals($"ms-appx-web://microsoft.aad.brokerplugin/{client:D}", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use a supported desktop redirect URI or omit RedirectUri for Microsoft sign-in.");
        }
        if (fields.Value("prompt") is string prompt &&
            (method is not ("microsoft" or "browser") || prompt.ToUpperInvariant() is not ("AUTO" or "ALWAYS")))
            throw new InvalidOperationException("Interactive Microsoft sign-in supports LoginPrompt=Auto or Always.");
        if (fields.Value("store") is string store &&
            (method != "installed" || !store.Equals("My", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Choose an installed certificate from your Windows Personal store (My).");
        if (method is not ("microsoft" or "browser" or "secret" or "installed" or "pfx") ||
            selectedMethod != null && method != selectedMethod ||
            secret != null && method != "secret" || thumbprint != null && method != "installed")
            throw new InvalidOperationException("The sign-in method and supplied credential must match. Use a single method.");
        label = label?.Trim(' ');
        if (label is { Length: > 80 } ||
            label?.Any(c => c is ';' or '=' || char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) == true)
            throw new InvalidOperationException("Enter a short, plain environment name.");
        if (NativeTraceAccess.Index(access) < 0) throw Invalid();

        return new ConnectionInput
        {
            Origin = origin, TenantId = tenant, OrganizationId = organization, ClientId = client,
            Method = method, AccessLevel = access, RememberEnvironment = remember,
            DisplayName = string.IsNullOrWhiteSpace(label) ? null : label.Trim(),
            Credential = secret != null ? DesktopCredential.Secret(secret) :
                thumbprint != null ? Installed(thumbprint) : null
        };
    }

    private static Guid? Id(string? text)
    {
        if (text == null) return null;
        if (Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty) return id;
        throw new InvalidOperationException("Use a nonempty GUID for each client, tenant or organization ID.");
    }

    private static DesktopCredential Installed(string thumbprint)
    {
        var hex = thumbprint.Replace(" ", "");
        if (hex.Length is not (40 or 64) || !hex.All(char.IsAsciiHexDigit))
            throw new InvalidOperationException("Enter a 40 or 64 digit hexadecimal certificate thumbprint.");
        // The saved credential format uses SHA-256. A Windows thumbprint is only a lookup
        // key. DesktopCredential.Certificate checks certificate validity and signing use.
        if (hex.Length == 64) return new(CredentialKind.Installed, Convert.FromHexString(hex));
        try
        {
            using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            var all = store.Certificates;
            try
            {
                var matches = all.Where(c => c.Thumbprint.Equals(hex, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count == 1) return new(CredentialKind.Installed, matches[0].GetCertHash(HashAlgorithmName.SHA256));
            }
            finally { foreach (var cert in all) cert.Dispose(); }
        }
        catch (CryptographicException) { }
        throw new InvalidOperationException("No unique certificate matches this thumbprint in your Windows Personal store.");
    }
}
