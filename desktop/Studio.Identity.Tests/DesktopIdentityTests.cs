using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Studio.Dataverse;
using Xunit;

namespace Studio.Identity.Tests;

public sealed class DesktopIdentityTests : IDisposable
{
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, "identity-test-" + Guid.NewGuid().ToString("N"));
    private readonly DesktopProfile profile = new(new Uri("https://studioexample.crm.dynamics.com"),
        Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private Dictionary<string, string> Configuration() => new()
    {
        ["STUDIO_DATAVERSE_ORIGIN"] = profile.Origin.AbsoluteUri,
        ["STUDIO_DATAVERSE_TENANT_ID"] = profile.TenantId.ToString(),
        ["STUDIO_DATAVERSE_ORGANIZATION_ID"] = profile.OrganizationId.ToString(),
        ["STUDIO_DESKTOP_CLIENT_ID"] = profile.PublicClientId.ToString(),
        ["STUDIO_DATAVERSE_APPLICATION_ID"] = profile.ApplicationId.ToString()
    };

    private string Settings() => JsonSerializer.Serialize(new
    {
        Origin = profile.Origin.AbsoluteUri, profile.TenantId, profile.OrganizationId, profile.PublicClientId
    });

    private void WriteSettings(string json)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "microsoft.json"), json);
    }

    [Fact]
    public void MicrosoftSettingsEnableOnlyDelegatedAccessAndNeverEnableAutomation()
    {
        Assert.Null(DesktopProfile.Load(directory, _ => null));
        WriteSettings(Settings());
        var settings = DesktopProfile.Load(directory, _ => null);
        Assert.Equal(profile with { ApplicationId = Guid.Empty }, settings);
        using var desktop = new DesktopIdentity(directory, settings);
        Assert.True(desktop.LiveConfigured);
        Assert.True(desktop.CanSignIn);
        Assert.False(desktop.CanUseApplication);
        using var offline = DesktopIdentity.Offline(directory);
        Assert.False(offline.LiveConfigured);
    }

    [Theory]
    [InlineData("Detail")]
    [InlineData("Classify")]
    [InlineData("Metadata")]
    public void DisplayPolicyRequiresTheSameMicrosoftConnection(string level)
    {
        WriteSettings(Settings());
        var path = Path.Combine(directory, "display.json");
        var data = new Dictionary<string, string>
        {
            ["Origin"] = profile.Origin.GetLeftPart(UriPartial.Authority),
            ["TenantId"] = profile.TenantId.ToString(),
            ["OrganizationId"] = profile.OrganizationId.ToString(),
            ["PublicClientId"] = profile.PublicClientId.ToString(),
            ["DisplayName"] = "Development",
            ["AccessLevel"] = level
        };
        File.WriteAllText(path, JsonSerializer.Serialize(data));
        var matched = DesktopProfile.Load(directory, _ => null);
        Assert.Equal(level, matched!.AccessLevel);
        Assert.Equal("Development", matched.DisplayName);
        Assert.Equal(Guid.Empty, matched.ApplicationId);
        var config = Configuration();
        Assert.Equal(profile, DesktopProfile.Load(directory, k => config.GetValueOrDefault(k)));
        foreach (var key in data.Keys.Append("Unexpected"))
        {
            var invalid = new Dictionary<string, string>(data)
            {
                [key] = key switch
                {
                    "Origin" => "https://other.crm.dynamics.com",
                    "DisplayName" => "Untrusted\u202e",
                    _ => Guid.NewGuid().ToString()
                }
            };
            File.WriteAllText(path, JsonSerializer.Serialize(invalid));
            Assert.Equal(profile with { ApplicationId = Guid.Empty }, DesktopProfile.Load(directory, _ => null));
        }
        foreach (var invalid in new[] { "null", "{", "[]", new string(' ', 4097), JsonSerializer.Serialize(data)[..^1] + ",\"AccessLevel\":\"Detail\"}" })
        {
            File.WriteAllText(path, invalid);
            Assert.Equal(profile with { ApplicationId = Guid.Empty }, DesktopProfile.Load(directory, _ => null));
        }
    }

    [Fact]
    public void AnyConnectionPinDisablesSettingsFallback()
    {
        WriteSettings(Settings());
        var config = Configuration();
        config["STUDIO_DATAVERSE_TENANT_ID"] = Guid.NewGuid().ToString();
        var result = DesktopProfile.Load(directory, k => config.GetValueOrDefault(k));
        Assert.Equal(Guid.Parse(config["STUDIO_DATAVERSE_TENANT_ID"]), result!.TenantId);
        Assert.Equal(profile.ApplicationId, result.ApplicationId);
        foreach (var pin in config.Keys)
        {
            Assert.Null(DesktopProfile.Load(directory, k => k == pin ? config[k] : null));
            Assert.Null(DesktopProfile.Load(directory, k => k == pin ? "" : null));
        }
    }

    [Theory]
    [InlineData("Origin")]
    [InlineData("ApplicationId")]
    [InlineData("ClientSecret")]
    [InlineData("Level")]
    [InlineData("anythingElse")]
    public void DuplicateAndUnexpectedSettingsAreRejected(string field)
    {
        WriteSettings(Settings()[..^1] + ",\"" + field + "\":\"" + profile.Origin.AbsoluteUri + "\"}");
        Assert.Null(DesktopProfile.Load(directory, _ => null));
    }

    [Fact]
    public void MalformedOrInvalidMicrosoftSettingsStayOffline()
    {
        var settings = Settings();
        foreach (var invalid in new[]
        {
            "{", "[]", "{}", "null", settings + "{}", new string(' ', 4096) + settings,
            settings.Replace("PublicClientId", "publicClientId"),
            settings.Replace(profile.PublicClientId.ToString(), Guid.Empty.ToString()),
            settings.Replace(profile.PublicClientId.ToString(), "malformed"),
            settings.Replace(profile.TenantId.ToString(), ""),
            settings.Replace(profile.OrganizationId.ToString(), "  "),
            settings.Replace(profile.Origin.AbsoluteUri, "http://example.org"),
            settings.Replace($"\"{profile.TenantId}\"", "null"),
            settings.Replace($"\"{profile.TenantId}\"", "{}"),
            settings.Replace($"\"{profile.TenantId}\"", "7")
        })
        {
            WriteSettings(invalid);
            Assert.Null(DesktopProfile.Load(directory, _ => null));
        }
    }

    [Fact]
    public void CapabilitiesComeFromPinnedConfigurationOnly()
    {
        var config = Configuration();
        Assert.Equal(profile, DesktopProfile.Read(key => config.GetValueOrDefault(key)));
        config.Remove("STUDIO_DESKTOP_CLIENT_ID");
        using var appOnly = new DesktopIdentity(directory, DesktopProfile.Read(key => config.GetValueOrDefault(key)));
        Assert.True(appOnly.CanUseApplication);
        Assert.False(appOnly.CanSignIn);
        config["STUDIO_DESKTOP_CLIENT_ID"] = profile.ApplicationId.ToString();
        Assert.Null(DesktopProfile.Read(key => config.GetValueOrDefault(key)));
        config.Remove("STUDIO_DATAVERSE_APPLICATION_ID");
        using var person = new DesktopIdentity(directory, DesktopProfile.Read(key => config.GetValueOrDefault(key)));
        Assert.True(person.CanSignIn);
        Assert.False(person.CanUseApplication);
    }

    [Theory]
    [InlineData("STUDIO_DATAVERSE_TENANT_ID", "common")]
    [InlineData("STUDIO_DATAVERSE_ORGANIZATION_ID", "00000000-0000-0000-0000-000000000000")]
    [InlineData("STUDIO_DATAVERSE_ORIGIN", "http://studioexample.crm.dynamics.com/")]
    [InlineData("STUDIO_DATAVERSE_ORIGIN", "https://studioexample.crm.dynamics.com/example")]
    [InlineData("STUDIO_DATAVERSE_ORIGIN", "https://studioexample.crm.dynamics.com.example.com")]
    public void InvalidPinsDisableLiveAccess(string name, string value)
    {
        var config = Configuration();
        config[name] = value;
        Assert.Null(DesktopProfile.Read(key => config.GetValueOrDefault(key)));
    }

    [Fact]
    public async Task NoLiveCallWithoutApprovedTargetMethodAndOwnerWindow()
    {
        using var empty = new DesktopIdentity(directory, null);
        Assert.False(empty.LiveConfigured);
        Assert.False(empty.CanSignIn);
        Assert.False(empty.CanUseApplication);
        await Assert.ThrowsAsync<InvalidOperationException>(() => empty.ConnectAsync(0, "secret", false, default));
        using var configured = new DesktopIdentity(directory, profile);
        await Assert.ThrowsAsync<InvalidOperationException>(() => configured.ConnectAsync(0, "secret", true, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => configured.ConnectAsync(0, "unknown", true, default));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            configured.ConnectAsync(0, "secret", true, new CancellationToken(true)));
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void ProtectedSecretSurvivesAppRestartAndIsIndependentlyForgettable()
    {
        var user = Guid.NewGuid();
        const string marker = "sample-value-ONLY-used-by-this-test";
        var saved = new CredentialStore(directory, profile.StorageKey);
        using var credential = DesktopCredential.Secret(marker);
        saved.Save(credential, user);
        Assert.DoesNotContain(marker, Encoding.UTF8.GetString(File.ReadAllBytes(saved.FilePath)));
        using (var first = new DesktopIdentity(directory, profile))
        {
            Assert.True(first.Remembered);
            first.SignOut();
        }
        using var second = new DesktopIdentity(directory, profile);
        Assert.True(second.Remembered);
        using var reopened = new CredentialStore(directory, profile.StorageKey).Read();
        Assert.Equal(user, reopened.ExpectedUser);
        Assert.Equal(CredentialKind.Secret, reopened.Kind);
        Assert.Equal(credential.Value, reopened.Value);
        Assert.True(second.Remembered);
        second.Forget();
        Assert.False(second.Remembered);
        second.Forget();
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(saved.FilePath)!));
    }

    [Fact]
    public void ForeignCiphertextCannotBeOpenedUnderAnotherTargetOrMode()
    {
        using var credential = DesktopCredential.Secret("synthetic");
        var source = new CredentialStore(directory, profile.StorageKey);
        source.Save(credential, Guid.NewGuid());
        var bindings = new[]
        {
            (profile with { OrganizationId = Guid.NewGuid() }).StorageKey,
            (profile with { TenantId = Guid.NewGuid() }).StorageKey,
            (profile with { ApplicationId = Guid.NewGuid() }).StorageKey,
            (profile with { Origin = new Uri("https://elsewhere.crm.dynamics.com") }).StorageKey,
            "unrelated-format"
        };
        foreach (var binding in bindings)
        {
            var other = new CredentialStore(directory, binding);
            Assert.False(other.Exists);
            File.Copy(source.FilePath, other.FilePath);
            Assert.Throws<CryptographicException>(other.Read);
        }
    }

    [Fact]
    public void DisposableInputIsClearedAndBadInputDoesNotReplaceEarlierSave()
    {
        var store = new CredentialStore(directory, profile.StorageKey);
        var input = DesktopCredential.Secret("synthetic-test-secret");
        using (input) store.Save(input, Guid.NewGuid());
        Assert.All(input.Value, b => Assert.Equal(0, b));
        using var invalid = new DesktopCredential(CredentialKind.Secret, []);
        Assert.Throws<InvalidDataException>(() => store.Save(invalid, Guid.NewGuid()));
        using var prior = store.Read();
        Assert.Equal("synthetic-test-secret", Encoding.UTF8.GetString(prior.Value));
        File.WriteAllBytes(store.FilePath, new byte[512 * 1024 + 1]);
        Assert.Throws<InvalidDataException>(store.Read);
    }

    [Fact]
    public void SyntheticPfxCanReconnectFromProtectedBytesAfterRemovingTheSource()
    {
        Directory.CreateDirectory(directory);
        var filename = Path.Combine(directory, "synthetic.pfx");
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Studio Identity Test", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        var testPassword = Guid.NewGuid().ToString();
        File.WriteAllBytes(filename, certificate.Export(X509ContentType.Pkcs12, testPassword));
        Assert.ThrowsAny<CryptographicException>(() => DesktopCredential.Pfx(filename, "wrong"));
        var store = new CredentialStore(directory, profile.StorageKey);
        using (var item = DesktopCredential.Pfx(filename, testPassword)) store.Save(item, Guid.NewGuid());
        File.Delete(filename);
        using var reopened = store.Read();
        using var loaded = reopened.Certificate();
        Assert.Equal(certificate.Thumbprint, loaded.Thumbprint);
        Assert.True(loaded.HasPrivateKey);
    }

    [Fact]
    public async Task OnlySetupCanLearnAnOmittedOrganizationAndItStillVerifiesBeforeReading()
    {
        var fake = new VerificationHandler(profile, Guid.NewGuid());
        using var transport = new HttpClient(fake);
        var client = new DataverseClient(transport);
        var unpinned = profile with { OrganizationId = Guid.Empty };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DesktopIdentity.VerifyAsync(client, unpinned, "sample", null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => DesktopIdentity.VerifyAsync(client,
            profile with { OrganizationId = Guid.NewGuid() }, "sample", null, default, discoverOrganization: true));
        Assert.Equal(0, fake.Probes);
        var verified = await DesktopIdentity.VerifyAsync(client, unpinned, "sample", null, default, discoverOrganization: true);
        Assert.Equal(profile.OrganizationId, verified.Environment.OrganizationId);
        Assert.Equal(1, fake.Probes);
    }

    [Fact]
    public async Task ExpectedOrganizationAndUserAreCheckedBeforeTraceProbe()
    {
        var user = Guid.NewGuid();
        var fake = new VerificationHandler(profile, user);
        using var transport = new HttpClient(fake);
        var client = new DataverseClient(transport);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DesktopIdentity.VerifyAsync(client, profile with { OrganizationId = Guid.NewGuid() }, "sample", null, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            DesktopIdentity.VerifyAsync(client, profile, "sample", Guid.NewGuid(), default));
        Assert.Equal(0, fake.Probes);
        var verified = await DesktopIdentity.VerifyAsync(client, profile, "sample", user, default);
        Assert.Equal(user, verified.UserId);
        Assert.Equal(1, fake.Probes);
        var access = new LiveAccess(verified, "test-bearer", "test-identity", DateTimeOffset.UtcNow.AddHours(1), true);
        Assert.DoesNotContain(access.Token, access.ToString());
        Assert.DoesNotContain(access.Token, JsonSerializer.Serialize(access));
    }

    private sealed class VerificationHandler(DesktopProfile pinned, Guid user) : HttpMessageHandler
    {
        internal int Probes { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("studioexample.api.crm.dynamics.com", request.RequestUri!.Host);
            Assert.Equal("sample", request.Headers.Authorization?.Parameter);
            object payload;
            if (request.RequestUri.AbsolutePath.Contains("RetrieveCurrentOrganization"))
                payload = new
                {
                    Detail = new
                    {
                        pinned.TenantId, pinned.OrganizationId, EnvironmentId = "example", State = 0, UrlName = "studioexample",
                        Endpoints = new
                        {
                            Keys = new[] { "WebApplication", "OrganizationService" },
                            Values = new[] { pinned.Origin.AbsoluteUri, pinned.Origin.AbsoluteUri + "XRMServices/2011/Organization.svc" }
                        }
                    }
                };
            else if (request.RequestUri.AbsolutePath.EndsWith("/WhoAmI"))
                payload = new { pinned.OrganizationId, UserId = user };
            else
            {
                Assert.EndsWith("/plugintracelogs", request.RequestUri.AbsolutePath);
                Assert.Equal("?$select=plugintracelogid,organizationid&$top=1", request.RequestUri.Query);
                Probes++;
                payload = new { value = Array.Empty<object>() };
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload, options: new JsonSerializerOptions())
            });
        }
    }
}
