using System.Text;
using System.Text.Json;
using Xunit;

namespace Studio.Identity.Tests;

public class ConnectionInputTests
{
    private const string Origin = "https://studio-test.crm4.dynamics.com";
    private const string Client = "10000000-0000-0000-0000-000000000001";
    private const string Tenant = "20000000-0000-0000-0000-000000000002";
    private const string Organization = "30000000-0000-0000-0000-000000000003";
    private const string Common = $"Url={Origin};ClientId={Client};";

    [Theory]
    [InlineData("microsoft")]
    [InlineData("browser")]
    [InlineData("secret")]
    [InlineData("installed")]
    [InlineData("pfx")]
    public async Task GuidedSetupUsesOnlyTheSelectedMethodAndPublicFields(string method)
    {
        using var input = ConnectionInput.FromFields(" " + Origin + "/ ", Client, method, " " + Tenant,
            "  Developer  ", "Classify", true);
        Assert.Equal(method, input.Method);
        Assert.Null(input.Credential);
        Assert.Equal("Developer", input.DisplayName);
        Assert.True(input.RememberEnvironment);
        Assert.False(input.RememberSignIn);
        var target = await DesktopIdentity.ResolveAsync(input, default);
        var personal = method is "microsoft" or "browser";
        Assert.Equal(new Uri(Origin), target.Origin);
        Assert.Equal(Guid.Parse(Tenant), target.TenantId);
        Assert.Equal(personal ? Guid.Parse(Client) : Guid.Empty, target.PublicClientId);
        Assert.Equal(personal ? Guid.Empty : Guid.Parse(Client), target.ApplicationId);
        Assert.Equal("Classify", target.AccessLevel);
        using var discover = ConnectionInput.FromFields(Origin, Client, method, "", "", "Metadata", false);
        Assert.Null(discover.TenantId);
        Assert.Null(discover.OrganizationId);
        Assert.False(discover.RememberEnvironment);
    }

    [Theory]
    [InlineData(Common + "ClientSecret=private-marker", Client, "secret", "")]
    [InlineData(Origin + "/?secret=private-marker", Client, "secret", "")]
    [InlineData(Origin + "\n", Client, "browser", "")]
    [InlineData(Origin, Client + ";Secret=private-marker", "secret", Tenant)]
    [InlineData(Origin, Client, "secret", Tenant + ";Secret=private-marker")]
    [InlineData(Origin, Client, "saved", "")]
    [InlineData(Origin, Client, "connectionString", "")]
    [InlineData(Origin, "", "microsoft", "")]
    public void GuidedFieldsCannotSupplyCredentialsOrChangeTheChosenMethod(
        string url, string client, string method, string tenant)
    {
        var failure = Assert.Throws<InvalidOperationException>(() =>
            ConnectionInput.FromFields(url, client, method, tenant, "", "Metadata", true));
        Assert.DoesNotContain("private-marker", failure.ToString());
    }

    [Theory]
    [InlineData("Url", "ClientId")]
    [InlineData("Server", "AppId")]
    [InlineData("ServiceUri", "ApplicationId")]
    [InlineData("Service Uri", "Client ID")]
    public void AliasesPinTheSameMicrosoftConnection(string url, string app)
    {
        using var parsed = ConnectionInput.Parse(
            $" {url} = HTTPS://Studio-Test.crm4.Dynamics.com:443/ ; {app} = {Client}; AuthenticationType=oauth; TenantId={Tenant}; OrganizationId={Organization}; LoginPrompt=Auto;RequireNewInstance=true;");
        Assert.Equal(new Uri(Origin), parsed.Origin);
        Assert.Equal(Guid.Parse(Client), parsed.ClientId);
        Assert.Equal(Guid.Parse(Tenant), parsed.TenantId);
        Assert.Equal(Guid.Parse(Organization), parsed.OrganizationId);
        Assert.Equal("microsoft", parsed.Method);
        Assert.Equal("Metadata", parsed.AccessLevel);
        Assert.True(parsed.RememberEnvironment);
        Assert.Null(parsed.Credential);
    }

    [Theory]
    [InlineData("", "microsoft")]
    [InlineData("authType=OAuth;RedirectUri=http://localhost", "browser")]
    [InlineData("authType=Browser", "browser")]
    [InlineData("AuthType=OAuth;ReplyUrl=ms-appx-web://microsoft.aad.brokerplugin/" + Client, "microsoft")]
    [InlineData("AuthType=clientsecret", "secret")]
    [InlineData("AuthType=Certificate", "installed")]
    [InlineData("AuthType=Pfx", "pfx")]
    public void OptionalFieldsAndPromptedCredentialsRemainAbsent(string parameters, string method)
    {
        using var parsed = ConnectionInput.Parse(Common + parameters);
        Assert.Equal(method, parsed.Method);
        Assert.Null(parsed.TenantId);
        Assert.Null(parsed.OrganizationId);
        Assert.Null(parsed.DisplayName);
        Assert.Null(parsed.Credential);
    }

    [Theory]
    [InlineData("AuthType=ClientSecret;ClientSecret=\"test;TenantId=ignored;quote\"\"=inside\";", "test;TenantId=ignored;quote\"=inside")]
    [InlineData("SECRET='test;''quoted'''", "test;'quoted'")]
    [InlineData("clientSecret=example=value==", "example=value==")]
    public void CredentialsStayInTheNativeDisposableAndCannotInjectSettings(string suffix, string expected)
    {
        using var parsed = ConnectionInput.Parse(Common + suffix);
        Assert.Equal("secret", parsed.Method);
        Assert.Null(parsed.TenantId);
        Assert.Equal(CredentialKind.Secret, parsed.Credential!.Kind);
        var buffer = parsed.Credential.Value;
        Assert.Equal(expected, Encoding.UTF8.GetString(buffer));
        Assert.Equal("{}", JsonSerializer.Serialize(parsed));
        Assert.DoesNotContain(expected, parsed.ToString());
        parsed.Dispose();
        Assert.All(buffer, b => Assert.Equal(0, b));
    }

    [Fact]
    public void InstalledReferenceUsesTheExistingDigestFormatWithoutReadingAFile()
    {
        var thumb = new string('B', 64);
        using var parsed = ConnectionInput.Parse(Common + "AuthType=Certificate;StoreName=My;CertThumbprint=" + thumb);
        Assert.Equal("installed", parsed.Method);
        Assert.Equal(CredentialKind.Installed, parsed.Credential!.Kind);
        Assert.Equal(thumb, Convert.ToHexString(parsed.Credential.Value));
    }

    [Theory]
    [InlineData("https://unexpected.example")]
    [InlineData("http://studio-test.crm.dynamics.com")]
    [InlineData(Origin + "/path")]
    [InlineData(Origin + "/?query=private-marker")]
    [InlineData("https://user:private-marker@studio-test.crm.dynamics.com")]
    [InlineData("https://studio-test.crm.dynamics.com.evil.test")]
    [InlineData("https://studio-test.crm.dynamics.com:1234")]
    public void OnlyTrustedDataverseOriginsCanBeProposed(string origin)
    {
        Reject($"Url={origin};ClientId={Client}");
    }

    [Theory]
    [InlineData("Url=https://another.crm.dynamics.com")]
    [InlineData("url=https://another.crm.dynamics.com")]
    [InlineData("Server=https://another.crm.dynamics.com")]
    [InlineData("ClientId=" + Client)]
    [InlineData("appid=" + Client)]
    [InlineData("TenantId=" + Tenant + ";Tenant=" + Tenant)]
    [InlineData("ClientSecret=test;Secret=private-marker")]
    [InlineData("AuthType=OAuth;AuthenticationType=ClientSecret")]
    [InlineData("AuthType=Office365")]
    [InlineData("Username=private-marker")]
    [InlineData("User Id=private-marker")]
    [InlineData("password=private-marker")]
    [InlineData("AccessToken=private-marker")]
    [InlineData("TokenCacheStorePath=private-marker")]
    [InlineData("AuthType=OAuth;ClientSecret=private-marker")]
    [InlineData("LoginPrompt=Never")]
    [InlineData("ReplyUrl=https://invalid.example")]
    [InlineData("RedirectUri=http://localhost/redirect")]
    [InlineData("RedirectUri=http://localhost;Secret=private-marker")]
    [InlineData("Secret=private-marker;Thumbprint=private-marker")]
    [InlineData("AuthType=Certificate;CertificateStoreName=Root")]
    [InlineData("AuthType=Certificate;Thumbprint=invalid")]
    [InlineData("AuthType=ClientSecret;Secret=")]
    [InlineData("ClientSecret=''")]
    [InlineData("Url=")]
    [InlineData("ClientId=;ClientId=" + Client)]
    [InlineData("OrganizationId=00000000-0000-0000-0000-000000000000")]
    [InlineData("TenantId=common")]
    [InlineData("DisplayName=private-marker")]
    [InlineData("AccessLevel=Detail")]
    [InlineData("AccessLevel=Unmasked")]
    [InlineData("Unmasked=true")]
    [InlineData("TraceAccess=Unmasked")]
    [InlineData("RememberEnvironment=true")]
    [InlineData("private-marker=forbidden")]
    [InlineData("ClientSecret=\"private-marker")]
    [InlineData("Secret=private-marker\u0000;AuthType=OAuth")]
    [InlineData("Secret=private-marker\r\n")]
    [InlineData("Secret=private-marker\u202e")]
    public void RejectsUnknownAmbiguousOrUnsafeInputWithoutEchoingIt(string suffix) => Reject(Common + suffix);

    private static void Reject(string input)
    {
        var error = Assert.Throws<InvalidOperationException>(() => ConnectionInput.Parse(input));
        Assert.DoesNotContain("private-marker", error.ToString());
        Assert.DoesNotContain(Client, error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void BoundsAndRequiredValuesAreEnforced()
    {
        Reject("");
        Reject("ClientId=" + Client);
        Reject("Url=" + Origin);
        Reject("Url=" + Origin + ";ClientId=invalid");
        Reject(Common + "Secret=" + new string('x', 4097));
        Reject(Common + new string(';', ConnectionInput.MaxLength));
    }

    [Fact]
    public void InteractiveOAuthAllowsBrowserChoiceUnlessRedirectPinsTheBroker()
    {
        using var input = ConnectionInput.Parse(Common + "AuthType=OAuth", null, "browser", null, "Detail", false);
        Assert.Equal("browser", input.Method);
        Assert.Throws<InvalidOperationException>(() => ConnectionInput.Parse(Common +
            "AuthType=OAuth;RedirectUri=ms-appx-web://microsoft.aad.brokerplugin/" + Client,
            null, "browser", null, "Detail", false));
    }

    [Fact]
    public void UnmaskedSessionRequiresASeparateNativeSelection()
    {
        using var original = ConnectionInput.Parse(Common);
        using var explicitChoice = ConnectionInput.Parse(Common, null, null, null, "Unmasked", true);
        using var guided = ConnectionInput.FromFields(Origin, Client, "browser", Tenant, "", "Unmasked", false);
        Assert.Equal("Metadata", original.AccessLevel);
        Assert.Equal("Unmasked", explicitChoice.AccessLevel);
        Assert.Equal("Unmasked", guided.AccessLevel);
        Assert.False(guided.RememberEnvironment);
        Assert.Equal("{}", JsonSerializer.Serialize(explicitChoice));
    }

    [Fact]
    public void BareUrlUsesOnlyExplicitNativeFormChoices()
    {
        using var parsed = ConnectionInput.Parse(Origin, Client, "secret", "  Development  ", "Detail", false);
        Assert.Equal(new Uri(Origin), parsed.Origin);
        Assert.Equal("secret", parsed.Method);
        Assert.Equal("Development", parsed.DisplayName);
        Assert.Equal("Detail", parsed.AccessLevel);
        Assert.False(parsed.RememberEnvironment);
        Assert.Null(parsed.Credential);
        using var settings = ConnectionInput.Parse("Url=" + Origin, Client, null, "  ", "Classify", true);
        Assert.Null(settings.DisplayName);
        Assert.Equal("microsoft", settings.Method);
        Assert.Throws<InvalidOperationException>(() => ConnectionInput.Parse(Common, Client, null, null, "Metadata", false));
        Assert.Throws<InvalidOperationException>(() => ConnectionInput.Parse(Common + "Secret=test", null, "microsoft", null, "Metadata", true));
        Assert.Throws<InvalidOperationException>(() => ConnectionInput.Parse(Common, null, null, null, "Elevated", true));
        foreach (var label in new[] {"x\u202e", "Secret=test", "x;y", "\n", new string('x', 81)})
            Assert.Throws<InvalidOperationException>(() => ConnectionInput.Parse(Common, null, null, label, "Metadata", true));
    }
}
