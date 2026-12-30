using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Azure;
using Azure.Core;
using Azure.Security.KeyVault.Keys;
using Azure.Security.KeyVault.Keys.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Identity.Client;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

public sealed class ApplicationTokenTests
{
    private static readonly Guid Tenant = Guid.NewGuid(), Client = Guid.NewGuid();
    private static readonly Identity Owner = new(Guid.NewGuid(), Guid.NewGuid(), "Test");
    private static readonly Uri Resource = new("https://nimbus.crm4.dynamics.com");
    private const string Key = "https://sample.vault.azure.net/keys/approved/1234567890abcdef1234567890abcdef";
    private const string Prefix = "Studio:ApplicationSigners:approved:";

    private static IConfiguration Configuration(string kind = "vault", X509Certificate2? cert = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection().Build();
        config["Studio:Origin"] = "https://localhost:7243";
        config["Studio:EnableInstalledCertificates"] = "true";
        config[Prefix + "Kind"] = kind;
        config[Prefix + "OwnerTenantId"] = Owner.TenantId.ToString();
        config[Prefix + "OwnerObjectId"] = Owner.ObjectId.ToString();
        config[Prefix + "TenantId"] = Tenant.ToString();
        config[Prefix + "ClientId"] = Client.ToString();
        config[Prefix + "Origin"] = Resource.ToString();
        config[Prefix + "Shared"] = "false";
        config[Prefix + "KeyId"] = Key;
        config[Prefix + "VaultTenantId"] = Guid.NewGuid().ToString();
        config[Prefix + "SignerClientId"] = Guid.NewGuid().ToString();
        if (cert != null)
        {
            config[Prefix + "PublicCertificate"] = Convert.ToBase64String(cert.RawData);
            config[Prefix + "Thumbprint"] = cert.Thumbprint;
        }
        return config;
    }

    [Fact]
    public async Task CacheIsLocalToOneCredentialAndNeverTestsAnotherVersion()
    {
        using var http = new Entra();
        var tokens = new ApplicationTokens(Configuration(), new Host(), http);
        var first = tokens.Create(Owner, Tenant, Client, Resource, new("secret", "version-a"), false);
        using var handle = Assert.IsAssignableFrom<IDisposable>(first);
        Assert.Equal(Tenant, first.Account.TenantId);
        Assert.Equal(Client, first.Account.ObjectId);
        Assert.Equal("token-1", await first.AccessAsync(Resource, default));
        Assert.Equal("token-1", await first.AccessAsync(Resource, default));
        Assert.Single(http.Requests);
        await Assert.ThrowsAsync<StudioError>(() => first.AccessAsync(new Uri("https://other.crm4.dynamics.com"), default));
        Assert.Single(http.Requests);

        var second = tokens.Create(Owner, Tenant, Client, Resource, new("secret", "rejected-value"), false);
        using var replacement = Assert.IsAssignableFrom<IDisposable>(second);
        var denied = await Assert.ThrowsAsync<StudioError>(() => second.AccessAsync(Resource, default));
        Assert.DoesNotContain("rejected-value", denied.ToString());
        Assert.Equal(2, http.Requests.Count);
        Assert.Equal("token-1", await first.AccessAsync(Resource, default));
        handle.Dispose();
        await Assert.ThrowsAsync<StudioError>(() => first.AccessAsync(Resource, default));
    }

    [Fact]
    public void InvalidTargetsAndCredentialMixesFailBeforeExchange()
    {
        using var http = new Entra();
        var tokens = new ApplicationTokens(Configuration(), new Host(), http);
        var secret = new ApplicationCredential("secret", "valid");
        Assert.Throws<DataverseException>(() => tokens.Create(Owner, Tenant, Client, new("https://localhost"), secret, false));
        Assert.Throws<StudioError>(() => tokens.Create(Owner, StudioAuth.Personal, Client, Resource, secret, false));
        Assert.Throws<StudioError>(() => tokens.Create(Owner, Tenant, Guid.Empty, Resource, secret, false));
        foreach (var input in new ApplicationCredential[]
        {
            new("secret", ""), new("secret", "value", Reference: "alias"), new("secret", "value", Password: "ignored"),
            new("pfx", "value", [1, 2]), new("vault", Reference: "approved:key"), new("vault", Reference: Key),
            new("installed", Reference: "../approved"), new("other", "value")
        })
            Assert.Throws<StudioError>(() => tokens.Create(Owner, Tenant, Client, Resource, input, false));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task PfxHandlesUseAnEphemeralCopyWithoutKeepingUploadPassword()
    {
        using var cert = Certificate();
        var upload = new ApplicationCredential("pfx", Pfx: cert.Export(X509ContentType.Pfx, "test-password"), Password: "test-password");
        var prepared = ApplicationTokens.Prepare(upload);
        Assert.Null(prepared.Password);
        upload.ClearBytes();
        using var http = new Entra();
        var tokens = new ApplicationTokens(Configuration(), new Host(), http);
        var delegation = tokens.Create(Owner, Tenant, Client, Resource, prepared, false);
        prepared.ClearBytes();
        using var handle = Assert.IsAssignableFrom<IDisposable>(delegation);
        Assert.Equal("token-1", await delegation.AccessAsync(Resource, default));
        var body = Assert.Single(http.Requests);
        Assert.Contains("client_assertion=", body);
        Assert.DoesNotContain("test-password", body);
    }

    [Fact]
    public void PfxRejectsOversizedExpiredPasswordlessAndUnsuitableKeys()
    {
        using var cert = Certificate();
        using var expired = Certificate(expired: true);
        using var wrongUsage = Certificate(usage: X509KeyUsageFlags.KeyEncipherment);
        using var publicOnly = X509CertificateLoader.LoadCertificate(cert.RawData);
        foreach (var input in new[]
        {
            new ApplicationCredential("pfx", Pfx: new byte[1_048_577], Password: "x"),
            new("pfx", Pfx: cert.Export(X509ContentType.Pfx, "x"), Password: "incorrect"),
            new("pfx", Pfx: cert.Export(X509ContentType.Pfx, "")),
            new("pfx", Pfx: expired.Export(X509ContentType.Pfx, "x"), Password: "x"),
            new("pfx", Pfx: wrongUsage.Export(X509ContentType.Pfx, "x"), Password: "x"),
            new("pfx", Pfx: publicOnly.Export(X509ContentType.Pfx, "x"), Password: "x")
        })
        {
            var error = Assert.Throws<StudioError>(() => ApplicationTokens.Prepare(input));
            Assert.DoesNotContain("incorrect", error.ToString());
            input.ClearBytes();
        }
    }

    [Theory]
    [InlineData("OwnerTenantId")]
    [InlineData("OwnerObjectId")]
    [InlineData("TenantId")]
    [InlineData("ClientId")]
    [InlineData("Origin")]
    [InlineData("Shared")]
    [InlineData("Kind")]
    [InlineData("KeyId")]
    [InlineData("VaultTenantId")]
    public void AliasCannotBeUsedOutsideItsExplicitScope(string changedField)
    {
        using var cert = Certificate();
        var config = Configuration(cert: cert);
        config[Prefix + changedField] = changedField switch
        {
            "Shared" => "true",
            "Origin" => "https://other.crm4.dynamics.com",
            "Kind" => "installed",
            "KeyId" => "https://sample.vault.azure.net/keys/approved",
            "VaultTenantId" => "common",
            _ => Guid.NewGuid().ToString()
        };
        var tokens = new ApplicationTokens(config, new Host());
        Assert.Throws<StudioError>(() => tokens.Create(Owner, Tenant, Client, Resource, new("vault", Reference: "approved"), false));
    }

    [Fact]
    public async Task VaultChallengeMustMatchBothThePinnedTenantAndResource()
    {
        var credential = new ApplicationTokens.VaultCredential(new FixtureCredential(), Tenant);
        var valid = new TokenRequestContext(["https://vault.azure.net/.default"], tenantId: Tenant.ToString());
        Assert.Equal("approved", (await credential.GetTokenAsync(valid, default)).Token);
        foreach (var challenge in new[]
        {
            new TokenRequestContext(["https://vault.azure.net/.default"], tenantId: Guid.NewGuid().ToString()),
            new TokenRequestContext(["https://vault.azure.net/.default"]),
            new TokenRequestContext(["https://other.test/.default"], tenantId: Tenant.ToString())
        })
            Assert.Throws<StudioError>(() => credential.GetToken(challenge, default));
    }

    [Fact]
    public async Task ReconfiguredVaultReferencesCannotReuseAPriorCachedToken()
    {
        using var http = new Entra();
        using var cert = Certificate();
        var config = Configuration(cert: cert);
        var signer = new Vault(cert, "approved");
        var tokens = new ApplicationTokens(config, new Host(), http) { VaultClient = (_, _) => signer };
        var delegation = tokens.Create(Owner, Tenant, Client, Resource, new("vault", Reference: "approved"), false);
        using var handle = Assert.IsAssignableFrom<IDisposable>(delegation);
        Assert.Equal("token-1", await delegation.AccessAsync(Resource, default));
        config[Prefix + "KeyId"] = Key[..^1] + "1";
        await Assert.ThrowsAsync<StudioError>(() => delegation.AccessAsync(Resource, default));
        Assert.Equal(1, signer.Calls);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task InstalledKeyIsLimitedToAnApprovedLocalProcessAndNotAPublisherCertificate()
    {
        using var http = new Entra();
        using var cert = Certificate();
        var config = Configuration("installed", cert);
        var host = new Host();
        var loaded = 0;
        var tokens = new ApplicationTokens(config, host, http)
        {
            InstalledCertificate = thumbprint =>
            {
                loaded++;
                Assert.Equal(cert.Thumbprint, thumbprint);
                return new X509Certificate2(cert);
            }
        };
        IDelegation Open() => tokens.Create(Owner, Tenant, Client, Resource, new("installed", Reference: "approved"), false);
        Assert.Throws<StudioError>(Open);
        host.EnvironmentName = Environments.Development;
        config["Studio:Owner:Thumbprint"] = cert.Thumbprint;
        Assert.Throws<StudioError>(Open);
        config["Studio:Owner:Thumbprint"] = null;
        config["Studio:Origin"] = "https://hosted.test";
        Assert.Throws<StudioError>(Open);
        Assert.Equal(0, loaded);
        config["Studio:Origin"] = "https://localhost:7243";
        var delegation = Open();
        using var handle = Assert.IsAssignableFrom<IDisposable>(delegation);
        Assert.Equal("token-1", await delegation.AccessAsync(Resource, default));
        Assert.Equal(1, loaded);
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("denied")]
    [InlineData("outage")]
    [InlineData("wrong-version")]
    [InlineData("wrong-key")]
    public async Task VaultSignsOnlyPinnedShortLivedAssertions(string outcome)
    {
        using var http = new Entra();
        using var cert = Certificate();
        var signer = new Vault(cert, outcome);
        var tokens = new ApplicationTokens(Configuration(cert: cert), new Host(), http)
        {
            VaultClient = (key, _) => { Assert.Equal(Key, key.OriginalString); return signer; }
        };
        var delegation = tokens.Create(Owner, Tenant, Client, Resource, new("vault", Reference: "approved"), false);
        var handle = Assert.IsAssignableFrom<IDisposable>(delegation);
        if (outcome == "approved")
        {
            Assert.Equal("token-1", await delegation.AccessAsync(Resource, default));
            var assertion = QueryHelpers.ParseQuery(Assert.Single(http.Requests))["client_assertion"].ToString().Split('.');
            Assert.Equal(3, assertion.Length);
            using var header = JsonDocument.Parse(WebEncoders.Base64UrlDecode(assertion[0]));
            Assert.Equal("PS256", header.RootElement.GetProperty("alg").GetString());
            Assert.Equal(WebEncoders.Base64UrlEncode(cert.GetCertHash(HashAlgorithmName.SHA256)),
                header.RootElement.GetProperty("x5t#S256").GetString());
            using var payload = JsonDocument.Parse(WebEncoders.Base64UrlDecode(assertion[1]));
            var claims = payload.RootElement;
            Assert.Equal($"https://login.microsoftonline.com/{Tenant:D}/oauth2/v2.0/token", claims.GetProperty("aud").GetString());
            Assert.Equal(Client, claims.GetProperty("sub").GetGuid());
            Assert.Equal(Client, claims.GetProperty("iss").GetGuid());
            Assert.InRange(claims.GetProperty("exp").GetInt64() - claims.GetProperty("nbf").GetInt64(), 60, 600);
        }
        else
        {
            var denied = await Assert.ThrowsAsync<StudioError>(() => delegation.AccessAsync(Resource, default));
            Assert.DoesNotContain(Key, denied.ToString());
            Assert.Empty(http.Requests);
        }
        handle.Dispose();
        await Assert.ThrowsAsync<StudioError>(() => delegation.AccessAsync(Resource, default));
        Assert.Equal(1, signer.Calls);
    }

    private static X509Certificate2 Certificate(bool expired = false, X509KeyUsageFlags usage = X509KeyUsageFlags.DigitalSignature)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=fixture", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(expired ? -1 : 1));
    }

    private sealed class Vault(X509Certificate2 cert, string outcome) : CryptographyClient
    {
        public int Calls { get; private set; }
        public override Task<SignResult> SignDataAsync(SignatureAlgorithm algorithm, byte[] data, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(SignatureAlgorithm.PS256, algorithm);
            if (outcome == "denied") throw new RequestFailedException(403, Key);
            if (outcome == "outage") throw new HttpRequestException(Key);
            using var key = outcome == "wrong-key" ? RSA.Create(2048) : cert.GetRSAPrivateKey()!;
            var signature = key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pss);
            return Task.FromResult(CryptographyModelFactory.SignResult(outcome == "wrong-version" ? Key + "0" : Key,
                signature, algorithm));
        }
    }

    private sealed class FixtureCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("approved", DateTimeOffset.UtcNow.AddHours(1));
        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }

    private sealed class Host : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Entra : HttpMessageHandler, IMsalHttpClientFactory
    {
        public List<string> Requests { get; } = [];
        public HttpClient GetHttpClient() => new(this, disposeHandler: false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal($"https://login.microsoftonline.com/{Tenant:D}/oauth2/v2.0/token", request.RequestUri!.GetLeftPart(UriPartial.Path));
            var body = await request.Content!.ReadAsStringAsync(ct);
            var fields = QueryHelpers.ParseQuery(body);
            Assert.Equal("client_credentials", fields["grant_type"].ToString());
            Assert.Equal(Client.ToString(), fields["client_id"].ToString());
            Assert.Equal(StudioAuth.Scope(Resource), fields["scope"].ToString());
            Requests.Add(body);
            if (body.Contains("rejected-value"))
                return new(HttpStatusCode.BadRequest) { Content = new StringContent("""{"error":"invalid_client","error_description":"rejected-value"}""") };
            return new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    access_token = $"token-{Requests.Count}", token_type = "Bearer", expires_in = 3600
                }))
            };
        }
    }
}
