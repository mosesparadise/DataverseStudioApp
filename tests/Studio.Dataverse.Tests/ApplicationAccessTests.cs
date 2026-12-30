using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Studio.Dataverse.Tests;

public sealed class ApplicationAccessTests
{
    private const string Origin = "https://nimbus.crm4.dynamics.com";
    private const string Api = "https://nimbus.api.crm4.dynamics.com";
    private const string Template = "627090ff-40a3-4053-8790-584edc5be201";
    private static readonly Guid Tenant = Guid.NewGuid(), Organization = Guid.NewGuid(), User = Guid.NewGuid();
    private static readonly string EnvironmentId = Guid.NewGuid().ToString();
    private static readonly VerifiedEnvironment Target = new(
        new(Tenant, Organization, EnvironmentId, "Nimbus", new(Origin), new(Api)), User, "unknown");
    private static object Details(Guid? tenant = null, string state = "Enabled", string web = Origin,
        string api = Api, string name = "nimbus") => new
    {
        Detail = new
        {
            OrganizationId = Organization,
            EnvironmentId,
            TenantId = tenant ?? Tenant,
            State = state,
            UrlName = name,
            FriendlyName = "Nimbus",
            Endpoints = new
            {
                Keys = new[] { "WebApplication", "OrganizationService" },
                Values = new[] { web + "/", api + "/XRMServices/2011/Organization.svc" }
            }
        }
    };
    private static readonly object Who = new { OrganizationId = Organization, UserId = User };

    [Theory]
    [InlineData("https://nimbus.crm4.dynamics.com:9443")]
    [InlineData("https://nimbus.crm4.dynamics.com?next=foo")]
    [InlineData("https://nimbus.crm4.dynamics.com#")]
    [InlineData("https://nimbus.crm4.dynamics.com/path/..")]
    [InlineData("https://nimbus.crm4.dynamics.com/\n")]
    [InlineData("http://nimbus.crm4.dynamics.com")]
    [InlineData("https://nimbus.crm4.dynamics.com.example.org")]
    [InlineData("https://nimbus.api.crm4.dynamics.com")]
    [InlineData("https://nimbus.crm9.dynamics.com")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://a@org.crm.dynamics.com")]
    [InlineData("https://nimbus.crm4.dynamıcs.com")]
    public void RejectsUntrustedResourceBeforeAcquiringOrSendingToken(string origin)
    {
        var error = Assert.Throws<DataverseException>(() => DataverseTransport.ValidateOrigin(origin));
        Assert.Equal("invalid_environment", error.Code);
    }

    [Fact]
    public async Task AppIdentityHasNoDiscoveryOrTraceSideEffects()
    {
        var origin = DataverseTransport.ValidateOrigin("HTTPS://NIMBUS.CRM4.DYNAMICS.COM:443/");
        Assert.Equal(new Uri(Origin), origin);
        using var script = new Script(Details(), Who, Who, new { value = Array.Empty<object>() });
        using var http = new HttpClient(script);
        var reader = new DataverseClient(http);
        var verified = await reader.IdentifyApplicationAsync(Tenant, origin, "app", default);
        Assert.Equal(Target, verified);
        Assert.Equal(2, script.Calls.Count);
        Assert.StartsWith(Api + "/api/data/v9.2/RetrieveCurrentOrganization(", script.Calls[0]);
        Assert.Equal(Api + "/api/data/v9.2/WhoAmI", script.Calls[1]);

        // Only the separate, post-policy probe requests trace metadata.
        Assert.Equal(verified, await reader.VerifyAsync(verified.Environment, "app", false, default));
        Assert.EndsWith("plugintracelogs?$select=plugintracelogid,organizationid&$top=1", script.Calls[3]);
    }

    [Fact]
    public async Task MicrosoftDefaultEnvironmentShapeMatchesDelegatedDiscovery()
    {
        // Section 4 of Microsoft's Web API functions and actions sample. The URL label
        // and the organization's unique name are independent, as are State's JSON types.
        var environmentId = "Default-" + Tenant.ToString("D");
        var discovered = new
        {
            TenantId = Tenant, Id = Organization, State = 0, EnvironmentId = environmentId,
            Url = Origin, ApiUrl = Api, FriendlyName = "Nimbus"
        };
        var detail = new
        {
            OrganizationId = Organization, TenantId = Tenant, EnvironmentId = environmentId,
            FriendlyName = "Nimbus", UrlName = "nimbus", UniqueName = "org0335df44", State = "Enabled",
            Endpoints = new
            {
                Count = 3, IsReadOnly = false,
                Keys = new[] { "WebApplication", "OrganizationService", "OrganizationDataService" },
                Values = new[]
                {
                    Origin + "/", Origin + "/XRMServices/2011/Organization.svc",
                    Origin + "/XRMServices/2011/OrganizationData.svc"
                }
            }
        };
        using var script = new Script(new { value = new[] { discovered } }, new { Detail = detail }, Who);
        using var http = new HttpClient(script);
        var client = new DataverseClient(http);
        var delegated = Assert.Single(await client.DiscoverAsync(Tenant, "app", default));
        var direct = await client.IdentifyApplicationAsync(Tenant, new(Origin), "app", default);
        Assert.Equal(delegated, direct.Environment);
        Assert.EndsWith("RetrieveCurrentOrganization(AccessType=@p1)?@p1=Microsoft.Dynamics.CRM.EndpointAccessType'Default'",
            script.Calls[1]);
    }

    [Fact]
    public async Task InvalidOrganizationEvidenceStopsBeforeWhoAmI()
    {
        foreach (var response in new[]
        {
            Details(tenant: Guid.NewGuid()), Details(state: "Disabled"), Details(name: "other"),
            Details(web: "https://wrong.crm4.dynamics.com"), Details(api: "https://other.api.crm4.dynamics.com"),
            Details(api: Api + "/other-path"), Details(web: Origin + "/"),
            new { Detail = new { TenantId = Tenant, OrganizationId = Organization } }
        })
        {
            using var script = new Script(response);
            using var http = new HttpClient(script);
            var error = await Assert.ThrowsAsync<DataverseException>(() =>
                new DataverseClient(http).IdentifyApplicationAsync(Tenant, new(Origin), "app", default));
            Assert.Equal("organization_mismatch", error.Code);
            Assert.Single(script.Calls);
        }
    }

    [Fact]
    public async Task RejectsChangedOrganizationDuringApplicationVerification()
    {
        using var script = new Script(Details(), new { OrganizationId = Guid.NewGuid(), UserId = User });
        using var http = new HttpClient(script);
        var error = await Assert.ThrowsAsync<DataverseException>(() =>
            new DataverseClient(http).IdentifyApplicationAsync(Tenant, new(Origin), "app", default));
        Assert.Equal("organization_mismatch", error.Code);
        Assert.Equal(2, script.Calls.Count);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task AdministratorProofRequiresTheHumanCallerAndRoleTemplate(bool direct, bool fromTeam)
    {
        object Match(bool grant) => new { value = grant ? new[] { new { systemuserid = User } } : [] };
        using var script = new Script(Who, Match(direct), Match(fromTeam));
        using var http = new HttpClient(script);
        Assert.Equal(direct || fromTeam, await new DataverseClient(http).IsAdministratorAsync(Target, "app", default));
        Assert.Equal(direct ? 2 : 3, script.Calls.Count);
        Assert.All(script.Calls.Skip(1), url =>
        {
            var query = Uri.UnescapeDataString(url);
            Assert.StartsWith(Api + "/api/data/v9.2/systemusers?fetchXml=", query);
            Assert.Contains(User.ToString(), query);
            Assert.Contains("applicationid", query);
            Assert.Contains("isdisabled", query);
            Assert.Contains(Template, query, StringComparison.OrdinalIgnoreCase);
        });
        Assert.Contains("systemuserroles", script.Calls[1]);
        if (!direct)
        {
            Assert.Contains("teammembership", script.Calls[2]);
            Assert.Contains("teamroles", script.Calls[2]);
        }
    }

    [Fact]
    public async Task ConflictingRoleEvidenceCannotFallBackToAnotherMembership()
    {
        using var script = new Script(Who, new { value = new[] { new { systemuserid = Guid.NewGuid() } } },
            new { value = new[] { new { systemuserid = User } } });
        using var http = new HttpClient(script);
        var error = await Assert.ThrowsAsync<DataverseException>(() =>
            new DataverseClient(http).IsAdministratorAsync(Target, "app", default));
        Assert.Equal("user_mismatch", error.Code);
        Assert.Equal(2, script.Calls.Count);
    }

    [Fact]
    public async Task ChangedCallerCannotProveAdministratorStatus()
    {
        using var script = new Script(new { OrganizationId = Organization, UserId = Guid.NewGuid() });
        using var http = new HttpClient(script);
        var error = await Assert.ThrowsAsync<DataverseException>(() =>
            new DataverseClient(http).IsAdministratorAsync(Target, "app", default));
        Assert.Equal("user_mismatch", error.Code);
        Assert.Single(script.Calls);
    }

    private sealed class Script(params object[] responses) : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer app", request.Headers.Authorization?.ToString());
            var reply = responses[Calls.Count];
            Calls.Add(request.RequestUri!.OriginalString);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(reply, options: new JsonSerializerOptions())
            });
        }
    }
}
