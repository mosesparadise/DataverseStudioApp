using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Identity.Client;
using Studio.Dataverse;

namespace Studio.Web;

// Each verified connection owns one confidential client. No shared MSAL cache, refresh token,
// or public API for acquiring a token for a different tenant or resource.
internal sealed partial class ApplicationTokens(
    IConfiguration config, IHostEnvironment host, IMsalHttpClientFactory? transport = null) : IApplicationTokens
{
    private const int MaxPfxBytes = 256 * 1024;
    private const string Login = "https://login.microsoftonline.com/";
    private static readonly AuthorityHttp Authority = new();

    private sealed class AuthorityHttp : IMsalHttpClientFactory
    {
        private readonly HttpClient client = new(DataverseTransport.CreateHandler());
        public HttpClient GetHttpClient() => client;
    }

    // Only the upload boundary accepts a password. The resulting private bytes remain sensitive
    // until the caller clears them and may only be persisted through the protected credential store.
    internal static ApplicationCredential Prepare(ApplicationCredential credential)
    {
        ValidateShape(credential, upload: true);
        if (credential.Kind != "pfx") return credential;
        using var cert = Import(credential, exportable: true);
        try
        {
            return new("pfx", Pfx: cert.Export(X509ContentType.Pfx, string.Empty));
        }
        catch (CryptographicException) { throw InvalidCertificate(); }
    }

    public IDelegation Create(Identity owner, Guid tenantId, Guid clientId, Uri origin, ApplicationCredential credential, bool shared)
    {
        var resource = DataverseTransport.ValidateOrigin(origin.OriginalString);
        if (owner.TenantId == Guid.Empty || owner.ObjectId == Guid.Empty || tenantId == Guid.Empty
            || tenantId == StudioAuth.Personal || clientId == Guid.Empty)
            throw StudioError.Invalid();
        ValidateShape(credential, upload: false);

        var builder = ConfidentialClientApplicationBuilder.Create(clientId.ToString("D"))
            .WithAuthority(Login + tenantId.ToString("D")).WithInstanceDiscovery(false)
            .WithHttpClientFactory(transport ?? Authority);
        X509Certificate2? certificate = null;
        X509Certificate2? vaultIdentity = null;
        SignerApproval? alias = null;
        try
        {
            switch (credential.Kind)
            {
                case "secret":
                    builder.WithClientSecret(credential.Secret);
                    break;
                case "pfx":
                    certificate = Import(credential, exportable: false);
                    builder.WithCertificate(certificate);
                    break;
                case "installed":
                case "vault":
                    alias = ApprovedAlias(credential, owner, tenantId, clientId, resource, shared);
                    if (credential.Kind == "installed")
                    {
                        certificate = LocalCertificate(alias);
                        builder.WithCertificate(certificate);
                    }
                    else
                    {
                        certificate = PublicCertificate(alias);
                        var signer = VaultSigner(alias, tenantId, clientId, certificate, ref vaultIdentity);
                        builder.WithClientAssertion(signer);
                    }
                    break;
            }
            var result = new ApplicationDelegation(new(tenantId, clientId, $"Application {clientId:D}"),
                resource, builder.Build(), certificate, vaultIdentity, alias);
            certificate = vaultIdentity = null; // ownership transferred
            return result;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or FormatException
                                   or MsalException or UnauthorizedAccessException or NotSupportedException)
        {
            throw InvalidCertificate();
        }
        finally
        {
            certificate?.Dispose();
            vaultIdentity?.Dispose();
        }
    }

    private static void ValidateShape(ApplicationCredential credential, bool upload)
    {
        if (credential is { Kind: "secret", Secret: { Length: <= 4096 } secret, Pfx: null, Password: null, Reference: null }
            && !string.IsNullOrWhiteSpace(secret) && !secret.Any(char.IsControl)) return;
        if (credential is { Kind: "pfx", Secret: null, Pfx.Length: > 0 and <= MaxPfxBytes, Reference: null }
            && (upload ? credential.Password is { Length: > 0 and <= 1024 } : credential.Password == null)) return;
        if (credential is { Kind: "vault" or "installed", Secret: null, Pfx: null, Password: null,
                Reference: { Length: > 0 and <= 64 } alias }
            && alias.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return;
        throw new StudioError(400, "invalid_credential",
            "Supply a single credential. Certificate uploads require a password and a PFX file up to 256 KiB.");
    }

    private static X509Certificate2 Import(ApplicationCredential credential, bool exportable)
    {
        try
        {
            var flags = X509KeyStorageFlags.EphemeralKeySet;
            if (exportable) flags |= X509KeyStorageFlags.Exportable;
            var cert = X509CertificateLoader.LoadPkcs12(credential.Pfx!, credential.Password ?? string.Empty, flags,
                new Pkcs12LoaderLimits
                {
                    MaxCertificates = 8, MaxKeys = 1, IndividualKdfIterationLimit = 500_000,
                    MacIterationLimit = 500_000, TotalKdfIterationLimit = 1_000_000
                });
            return CheckedCertificate(cert, privateKey: true);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException)
        {
            throw InvalidCertificate();
        }
    }

    private static X509Certificate2 CheckedCertificate(X509Certificate2 cert, bool privateKey)
    {
        try
        {
            CheckLifetime(cert);
            using var rsa = privateKey ? cert.GetRSAPrivateKey() : cert.GetRSAPublicKey();
            if (cert.HasPrivateKey != privateKey || rsa == null || rsa.KeySize < 2048
                || cert.Extensions.OfType<X509KeyUsageExtension>().Any(
                    ext => !ext.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature)))
                throw InvalidCertificate();
            return cert;
        }
        catch
        {
            cert.Dispose();
            throw;
        }
    }

    private static void CheckLifetime(X509Certificate2? cert)
    {
        if (cert != null && (cert.NotAfter <= DateTime.Now || cert.NotBefore > DateTime.Now))
            throw new StudioError(400, "certificate_expired", "The certificate is outside its validity period. Select a current certificate.");
    }

    private static StudioError InvalidCertificate() => new(400, "invalid_certificate",
        "Check the PFX password and certificate. Use an RSA signing key of at least 2048 bits.");

    private sealed class ApplicationDelegation(Identity account, Uri resource, IConfidentialClientApplication client,
        X509Certificate2? certificate, X509Certificate2? vaultIdentity, SignerApproval? alias) : IDelegation, IDisposable
    {
        public Identity Account => account;
        private IConfidentialClientApplication? application = client;
        private readonly CancellationTokenSource lifetime = new();
        private int fresh = 1;

        public async Task<string> AccessAsync(Uri origin, CancellationToken cancellation)
        {
            var app = Volatile.Read(ref application);
            if (app == null || DataverseTransport.ValidateOrigin(origin.OriginalString) != resource)
                throw StudioError.Changed();
            try
            {
                using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellation, lifetime.Token);
                request.CancelAfter(TimeSpan.FromSeconds(25));
                request.Token.ThrowIfCancellationRequested();
                alias?.RequireCurrent();
                CheckLifetime(certificate);
                CheckLifetime(vaultIdentity);
                var result = await app.AcquireTokenForClient([StudioAuth.Scope(resource)])
                    .WithForceRefresh(Interlocked.Exchange(ref fresh, 0) == 1)
                    .ExecuteAsync(request.Token);
                request.Token.ThrowIfCancellationRequested();
                alias?.RequireCurrent();
                if (Volatile.Read(ref application) == null || string.IsNullOrWhiteSpace(result.AccessToken)
                    || (!string.IsNullOrEmpty(result.TenantId)
                        && (!Guid.TryParse(result.TenantId, out var tenant) || tenant != Account.TenantId)))
                    throw StudioError.Changed();
                return result.AccessToken;
            }
            catch (Exception) when (Volatile.Read(ref application) == null) { throw StudioError.Changed(); }
            catch (MsalServiceException ex) when (ex.StatusCode is 429 or >= 500)
            {
                throw new StudioError(503, "authority_unavailable", "Microsoft sign-in is temporarily unavailable. Try again later.");
            }
            catch (Exception ex) when (ex is MsalException or CryptographicException or HttpRequestException)
            {
                throw new StudioError(400, "credential_rejected",
                    "Application sign-in failed. Check the tenant, application ID and active credential.");
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref application, null) == null) return;
            lifetime.Cancel();
            lifetime.Dispose();
            certificate?.Dispose();
            vaultIdentity?.Dispose();
        }
    }
}
