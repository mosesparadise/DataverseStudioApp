using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Security.KeyVault.Keys.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Identity.Client;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed partial class ApplicationTokens
{
    internal Func<string, X509Certificate2> InstalledCertificate { get; init; } = FindCertificate;
    internal Func<Uri, TokenCredential, CryptographyClient> VaultClient { get; init; } = CreateVaultClient;

    private static StudioError Unavailable() => new(403, "signer_unavailable",
        "No approved signing reference is available for this user, application and environment.");
    private static StudioError VaultUnavailable() => new(503, "signing_unavailable",
        "The approved vault could not sign the request. Check key access, version and availability.");

    private static Guid RequiredId(string? input) =>
        Guid.TryParseExact(input, "D", out var id) && id != Guid.Empty ? id : throw Unavailable();

    // Pin the precise approved version for the lifetime of the client. After a server-side
    // reference change, require a fresh verification even if MSAL still holds a valid token.
    private sealed class SignerApproval(IConfigurationSection source)
    {
        private static readonly string[] Fields =
        [
            "Kind", "Shared", "TenantId", "ClientId", "Origin", "OwnerTenantId", "OwnerObjectId", "Thumbprint",
            "PublicCertificate", "KeyId", "VaultTenantId", "SignerClientId", "SignerCertificateThumbprint"
        ];
        private readonly Dictionary<string, string?> values = Fields.ToDictionary(key => key, key => source[key]);
        public string? this[string key] => values[key];
        public void RequireCurrent()
        {
            if (values.Any(pair => source[pair.Key] != pair.Value)) throw Unavailable();
        }
    }

    private SignerApproval ApprovedAlias(ApplicationCredential credential, Identity owner, Guid tenantId,
        Guid clientId, Uri origin, bool shared)
    {
        // The server chooses every target, credential and version. A reference can never be
        // interpreted as a configuration path, store thumbprint, arbitrary URI or key identifier.
        var alias = new SignerApproval(config.GetSection("Studio:ApplicationSigners:" + credential.Reference));
        if (alias["Kind"] != credential.Kind
            || !bool.TryParse(alias["Shared"], out var assigned) || assigned != shared
            || RequiredId(alias["TenantId"]) != tenantId || RequiredId(alias["ClientId"]) != clientId
            || alias["Origin"] is not string url || DataverseTransport.ValidateOrigin(url) != origin
            || (!shared && (RequiredId(alias["OwnerTenantId"]) != owner.TenantId
                || RequiredId(alias["OwnerObjectId"]) != owner.ObjectId)))
            throw Unavailable();
        return alias;
    }

    private bool PublisherCertificate(string thumbprint) =>
        thumbprint.Equals(config["Studio:Owner:Thumbprint"], StringComparison.OrdinalIgnoreCase)
        || thumbprint.Equals(config["Studio:Connector:Thumbprint"], StringComparison.OrdinalIgnoreCase);

    private X509Certificate2 LocalCertificate(SignerApproval alias)
    {
        if (!host.IsDevelopment() || !config.GetValue<bool>("Studio:EnableInstalledCertificates")
            || !Uri.TryCreate(config["Studio:Origin"], UriKind.Absolute, out var site)
            || !site.IsLoopback || site.Scheme != Uri.UriSchemeHttps
            || alias["Thumbprint"] is not string thumbprint
            || config.GetSection("Studio:ApplicationSigners").GetChildren().Any(
                signer => thumbprint.Equals(signer["SignerCertificateThumbprint"], StringComparison.OrdinalIgnoreCase)))
            throw Unavailable();
        return ApprovedCertificate(thumbprint);
    }

    private X509Certificate2 ApprovedCertificate(string thumbprint)
    {
        if (thumbprint.Length != 40 || !thumbprint.All(Uri.IsHexDigit) || PublisherCertificate(thumbprint))
            throw Unavailable();
        var cert = InstalledCertificate(thumbprint);
        if (thumbprint.Equals(cert.Thumbprint, StringComparison.OrdinalIgnoreCase))
            return CheckedCertificate(cert, privateKey: true);
        cert.Dispose();
        throw Unavailable();
    }

    private static X509Certificate2 FindCertificate(string thumbprint)
    {
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
        var certificates = store.Certificates;
        try
        {
            var matches = certificates.Where(cert =>
                thumbprint.Equals(cert.Thumbprint, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
            return matches.Length == 1 ? new X509Certificate2(matches[0]) : throw Unavailable();
        }
        finally
        {
            foreach (var certificate in certificates) certificate.Dispose();
        }
    }

    private X509Certificate2 PublicCertificate(SignerApproval alias)
    {
        if (alias["PublicCertificate"] is not { Length: > 0 and <= 32768 } encoded)
            throw Unavailable();
        var cert = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(encoded));
        if (!PublisherCertificate(cert.Thumbprint)) return CheckedCertificate(cert, privateKey: false);
        cert.Dispose();
        throw Unavailable();
    }

    [GeneratedRegex(@"\Ahttps://[a-z][a-z0-9-]{1,22}[a-z0-9]\.vault\.azure\.net/keys/[a-zA-Z0-9-]{1,127}/[a-f0-9]{32}\z")]
    private static partial Regex ApprovedKey();

    private Func<AssertionRequestOptions, Task<string>> VaultSigner(SignerApproval alias,
        Guid tenantId, Guid clientId, X509Certificate2 certificate, ref X509Certificate2? vaultIdentity)
    {
        if (alias["KeyId"] is not string id || !ApprovedKey().IsMatch(id)) throw Unavailable();
        var vaultTenant = RequiredId(alias["VaultTenantId"]);
        var signer = RequiredId(alias["SignerClientId"]);
        if (vaultTenant == StudioAuth.Personal || signer == clientId
            || signer == ParseId(config["Studio:Owner:ClientId"]) || signer == ParseId(config["Studio:Connector:ClientId"])
            || signer == ParseId(config["Studio:Applications:ManagedIdentityClientId"]))
            throw Unavailable();

        TokenCredential identity;
        if (alias["SignerCertificateThumbprint"] is string thumbprint)
        {
            if (thumbprint.Equals(certificate.Thumbprint, StringComparison.OrdinalIgnoreCase)) throw Unavailable();
            vaultIdentity = ApprovedCertificate(thumbprint);
            identity = new ClientCertificateCredential(vaultTenant.ToString("D"), signer.ToString("D"), vaultIdentity);
        }
        else
        {
            identity = new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(signer.ToString("D")));
        }
        var vault = VaultClient(new Uri(id), new VaultCredential(identity, vaultTenant));
        return options =>
        {
            alias.RequireCurrent();
            options.CancellationToken.ThrowIfCancellationRequested();
            return SignAsync(options, tenantId, clientId, certificate, vault, id);
        };

        static Guid ParseId(string? value) => Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty;
    }

    private static CryptographyClient CreateVaultClient(Uri key, TokenCredential identity)
    {
        var options = new CryptographyClientOptions();
        options.Diagnostics.IsLoggingContentEnabled = false;
        options.Retry.MaxRetries = 1;
        options.Retry.NetworkTimeout = TimeSpan.FromSeconds(8);
        return new CryptographyClient(key, identity, options);
    }

    // Check the challenge from the actual vault before requesting an identity token.
    internal sealed class VaultCredential(TokenCredential inner, Guid tenant) : TokenCredential
    {
        private static TokenRequestContext RequireTenant(TokenRequestContext context, Guid expected)
        {
            if (!Guid.TryParse(context.TenantId, out var actual) || actual != expected
                || context.Scopes is not ["https://vault.azure.net/.default"])
                throw Unavailable();
            return context;
        }

        public override AccessToken GetToken(TokenRequestContext context, CancellationToken cancellationToken) =>
            inner.GetToken(RequireTenant(context, tenant), cancellationToken);
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken cancellationToken) =>
            inner.GetTokenAsync(RequireTenant(context, tenant), cancellationToken);
    }

    // https://learn.microsoft.com/entra/identity-platform/certificate-credentials
    private static async Task<string> SignAsync(AssertionRequestOptions options, Guid tenantId, Guid clientId,
        X509Certificate2 certificate, CryptographyClient vault, string keyId)
    {
        var audience = $"{Login}{tenantId:D}/oauth2/v2.0/token";
        if (options.TokenEndpoint != audience || !Guid.TryParse(options.ClientID, out var requested) || requested != clientId)
            throw Unavailable();

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = new Dictionary<string, string>
        {
            ["alg"] = "PS256", ["typ"] = "JWT",
            ["x5t#S256"] = WebEncoders.Base64UrlEncode(certificate.GetCertHash(HashAlgorithmName.SHA256))
        };
        var claims = new
        {
            aud = audience, iss = clientId, sub = clientId,
            jti = Guid.NewGuid(), iat = now, nbf = now - 30, exp = now + 300
        };
        var text = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(header)) + "."
            + WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(claims));
        var bytes = Encoding.ASCII.GetBytes(text);
        try
        {
            var signature = await vault.SignDataAsync(SignatureAlgorithm.PS256, bytes, options.CancellationToken);
            using var rsa = certificate.GetRSAPublicKey();
            if (signature.KeyId != keyId || signature.Algorithm != SignatureAlgorithm.PS256 || rsa == null
                || !rsa.VerifyData(bytes, signature.Signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pss))
                throw VaultUnavailable();
            return text + "." + WebEncoders.Base64UrlEncode(signature.Signature);
        }
        catch (Exception ex) when (ex is RequestFailedException or AuthenticationFailedException
                                   or HttpRequestException or CryptographicException or NotSupportedException)
        {
            throw VaultUnavailable();
        }
    }
}
