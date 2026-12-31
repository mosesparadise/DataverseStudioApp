using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Identity.Client;
using Studio.Dataverse;
using Xunit;

namespace Studio.Identity.Tests;

public sealed class MicrosoftDiscoveryTests
{
    private static readonly Guid Client = Guid.NewGuid(), Home = Guid.NewGuid(), Guest = Guid.NewGuid();
    private static readonly Guid Org = Guid.NewGuid(), Caller = Guid.NewGuid();
    private const string Origin = "https://studioexample.crm.dynamics.com";
    private const string Api = "https://studioexample.api.crm.dynamics.com";

    private sealed class Account(Guid id) : IAccount
    {
        public string Username => "person@example.invalid";
        public string Environment => "login.microsoftonline.com";
        public AccountId HomeAccountId { get; } = new($"{id:D}.{Home:D}");
    }

    private static readonly Account User = new(Guid.NewGuid());
    private static AuthenticationResult Result(Guid tenant, IAccount? account, int minutes = 20) =>
        new("synthetic-" + tenant, false, null, DateTimeOffset.UtcNow.AddMinutes(minutes), default,
            tenant.ToString("D"), account, null, [MicrosoftDiscovery.Scope], Guid.NewGuid(), null, "Bearer");

    private sealed class Service(bool denied = false) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var address = request.RequestUri!;
            var bearer = request.Headers.Authorization?.Parameter;
            Assert.Equal(HttpMethod.Get, request.Method);
            Requests.Add(address.Host);
            object payload;
            if (address.Host == "globaldisco.crm.dynamics.com")
            {
                Assert.Equal("/api/discovery/v2.0/Instances", address.AbsolutePath);
                Assert.True(bearer == "synthetic-" + Home || bearer == "synthetic-" + Guest);
                if (denied) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
                payload = new
                {
                    value = new[]
                    {
                        new { Id = Org, TenantId = Guest, Url = Origin, ApiUrl = Api, State = 0, FriendlyName = "Studio Dev" },
                        new { Id = Guid.NewGuid(), TenantId = Home, Url = Origin, ApiUrl = Api, State = 1, FriendlyName = "Disabled" }
                    }
                };
            }
            else
            {
                Assert.Equal(new Uri(Api).Host, address.Host);
                Assert.Equal("synthetic-organization", bearer);
                if (address.AbsolutePath.Contains("RetrieveCurrentOrganization"))
                    payload = new { Detail = new
                    {
                        TenantId = Guest, OrganizationId = Org, EnvironmentId = "test", State = 0, UrlName = "studioexample",
                        Endpoints = new
                        {
                            Keys = new[] { "WebApplication", "OrganizationService" },
                            Values = new[] { Origin, Origin + "/XRMServices/2011/Organization.svc" }
                        }
                    }};
                else if (address.AbsolutePath.EndsWith("/WhoAmI"))
                    payload = new { OrganizationId = Org, UserId = Caller };
                else
                {
                    Assert.EndsWith("plugintracelogs?$select=plugintracelogid,organizationid&$top=1", address.AbsoluteUri);
                    payload = new { value = Array.Empty<object>() };
                }
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(payload, options: new JsonSerializerOptions())
            });
        }
    }

    private static DiscoverySelection Switch => new(null, Guest, null, "Metadata", false, false);

    [Fact]
    public async Task EmptyHomeListCanSwitchToAnAuthorizedTenantAndOnlyTheSelectedOrganizationIsVerified()
    {
        var service = new Service();
        using var http = new HttpClient(service);
        var client = new DataverseClient(http);
        var screens = 0;
        using var selected = await MicrosoftDiscovery.ChooseAsync(Client, Result(Home, User), client,
            (account, tenant) =>
            {
                Assert.Same(User, account);
                Assert.Equal(Guest, tenant);
                return Task.FromResult(Result(Guest, account));
            },
            (items, name, tenant) =>
            {
                screens++;
                Assert.Equal(User.Username, name);
                if (screens == 1)
                {
                    Assert.Equal(Home, tenant);
                    Assert.Empty(items);
                    return Task.FromResult(Switch);
                }
                Assert.Equal(Guest, tenant);
                var row = Assert.Single(items);
                Assert.Equal("Studio Dev", row.Name);
                return Task.FromResult(DiscoveryPrompt.Select(row, "", "Detail", true, true));
            }, default);
        Assert.Equal(2, screens);
        Assert.Equal(["globaldisco.crm.dynamics.com", "globaldisco.crm.dynamics.com"], service.Requests);
        var target = selected.Profile;
        Assert.Equal(new DesktopProfile(new Uri(Origin), Guest, Org, Client, Guid.Empty)
            { DisplayName = "Studio Dev", AccessLevel = "Detail" }, target);
        Assert.True(selected.RememberEnvironment && selected.RememberSignIn);
        Assert.DoesNotContain(User.Username, selected.ToString());
        var identity = await DesktopIdentity.VerifyAsync(client, target, "synthetic-organization", null, default);
        Assert.Equal(Caller, identity.UserId);
        Assert.Equal(6, service.Requests.Count);
    }

    [Theory]
    [InlineData("account")]
    [InlineData("tenant")]
    [InlineData("expired")]
    [InlineData("missing")]
    public async Task OnlyTheSameSignedInAccountMayContinueInTheRequestedTenant(string problem)
    {
        var service = new Service();
        using var http = new HttpClient(service);
        var wrong = problem switch
        {
            "account" => Result(Guest, new Account(Guid.NewGuid())),
            "tenant" => Result(Home, User),
            "expired" => Result(Guest, User, -1),
            _ => Result(Guest, null)
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() => MicrosoftDiscovery.ChooseAsync(
            Client, Result(Home, User), new(http), (_, _) => Task.FromResult(wrong),
            (_, _, _) => Task.FromResult(Switch), default));
        Assert.Single(service.Requests);
    }

    [Theory]
    [InlineData("origin")]
    [InlineData("tenant")]
    [InlineData("organization")]
    [InlineData("state")]
    public async Task StaleOrSubstitutedRowCannotBecomeATarget(string change)
    {
        var service = new Service();
        using var http = new HttpClient(service);
        await Assert.ThrowsAsync<InvalidOperationException>(() => MicrosoftDiscovery.ChooseAsync(Client,
            Result(Guest, User), new(http), (_, _) => throw new InvalidOperationException(),
            (items, _, _) =>
            {
                var row = Assert.Single(items);
                var other = change switch
                {
                    "origin" => row with { ResourceOrigin = new("https://other.crm.dynamics.com") },
                    "tenant" => row with { TenantId = Home },
                    "organization" => row with { OrganizationId = Guid.NewGuid() },
                    _ => row
                };
                return Task.FromResult(new DiscoverySelection(other, null, null, "Metadata", false, change == "state"));
            }, default));
        Assert.Single(service.Requests);
    }

    [Fact]
    public async Task ConfirmedOriginalsFromDiscoveryHaveAMaskedPersistentProfile()
    {
        using var http = new HttpClient(new Service());
        using var result = await MicrosoftDiscovery.ChooseAsync(Client, Result(Guest, User), new(http),
            (_, _) => throw new InvalidOperationException(),
            (items, _, _) => Task.FromResult(DiscoveryPrompt.Select(
                Assert.Single(items), "", "Unmasked", true, true)), default);
        Assert.Equal("Unmasked", result.Profile.AccessLevel);
        Assert.Equal("Detail", result.Profile.WithoutSessionAccess().AccessLevel);
        Assert.Equal(Guest, result.Profile.TenantId);
    }

    [Fact]
    public async Task DiscoveryDenialIsNotReportedAsMissingTraceAccess()
    {
        using var http = new HttpClient(new Service(true));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => MicrosoftDiscovery.ChooseAsync(
            Client, Result(Home, User), new(http), (_, _) => throw new Exception(), (_, _, _) => throw new Exception(), default));
        Assert.Contains("list Dataverse environments", error.Message);
        Assert.DoesNotContain("trace", error.Message);
        Assert.DoesNotContain("synthetic", error.Message);
    }

    [Fact]
    public async Task CancelingThePickerDoesNotContactAnyEnvironment()
    {
        var service = new Service();
        using var http = new HttpClient(service);
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MicrosoftDiscovery.ChooseAsync(
            Client, Result(Guest, User), new(http), (_, _) => throw new Exception(),
            (items, _, _) =>
            {
                cts.Cancel();
                return Task.FromResult(DiscoveryPrompt.Select(Assert.Single(items), "", "Detail", true, true));
            }, cts.Token));
        Assert.Single(service.Requests);
    }

    [Fact]
    public void DisposingAPendingSelectionClearsItsCache()
    {
        byte[] seed = [1, 2, 3];
        var pending = new DiscoveredConnection(new(new(Origin), Guest, Org, Client, Guid.Empty),
            User, false, false, seed);
        pending.Dispose();
        Assert.All(seed, b => Assert.Equal(0, b));
    }
}
