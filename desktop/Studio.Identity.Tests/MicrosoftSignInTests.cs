using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Identity.Client;
using Xunit;

namespace Studio.Identity.Tests;

public sealed class MicrosoftSignInTests
{
    private const string ClientId = "10000000-0000-0000-0000-000000000001";
    private const string ResourceTenant = "20000000-0000-0000-0000-000000000002";
    private const string HomeTenant = "30000000-0000-0000-0000-000000000003";
    private const string Cloud = "login.microsoftonline.com";
    private const string Origin = "https://studioexample.crm.dynamics.com/";
    private const string Scope = Origin + "user_impersonation";

    private sealed class Offline : IMsalHttpClientFactory
    {
        public HttpClient GetHttpClient() => throw new InvalidOperationException("No network is allowed.");
    }

    private static IPublicClientApplication Create() => PublicClientApplicationBuilder.Create(ClientId)
        .WithAuthority(AzureCloudInstance.AzurePublic, Guid.Parse(ResourceTenant))
        .WithInstanceDiscovery(false).WithHttpClientFactory(new Offline()).Build();

    private sealed class Renewal(Guid user, string scope = Scope, string token = "synthetic-access")
        : HttpMessageHandler, IMsalHttpClientFactory
    {
        public int Requests { get; private set; }
        public HttpClient GetHttpClient() => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(new Uri($"https://{Cloud}/{ResourceTenant}/oauth2/v2.0/token"), request.RequestUri);
            var clientInfo = JsonSerializer.SerializeToUtf8Bytes(new { uid = user, utid = HomeTenant });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    token_type = "Bearer", expires_in = 3600, scope,
                    access_token = token, refresh_token = "synthetic-renewal",
                    client_info = Convert.ToBase64String(clientInfo).TrimEnd('=')
                })
            });
        }
    }

    private static AuthenticationResult Result(IAccount? account) =>
        new("synthetic", false, null, DateTimeOffset.UtcNow.AddHours(1), default, ResourceTenant,
            account, null, ["user_impersonation"], Guid.NewGuid(), null, "Bearer");

    // Feed the installed MSAL serializer an isolated set of synthetic guest accounts.
    private static byte[] Cache(params Guid[] users)
    {
        string Home(Guid id) => $"{id:D}.{HomeTenant}";
        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            Account = users.ToDictionary(u => $"{Home(u)}-{Cloud}-mssts-{ResourceTenant}", u => new
            {
                home_account_id = Home(u), environment = Cloud, realm = ResourceTenant, authority_type = "MSSTS",
                local_account_id = u.ToString(), username = $"{u:N}@example.invalid"
            }),
            RefreshToken = users.ToDictionary(u => $"{Home(u)}-{Cloud}-refreshtoken-{ClientId}--", u => new
            {
                home_account_id = Home(u), environment = Cloud, credential_type = "RefreshToken",
                client_id = ClientId, secret = "synthetic"
            })
        });
    }

    [Fact]
    public async Task GuestDiscoveryCanSilentlyAcquireForTheSelectedOriginWithoutRetainingTheDiscoveryBearer()
    {
        var user = Guid.NewGuid();
        using var global = new Renewal(user, MicrosoftDiscovery.Scope, "synthetic-discovery");
        using var environment = new Renewal(user);
        static IPublicClientApplication App(Renewal handler) => PublicClientApplicationBuilder.Create(ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, AadAuthorityAudience.AzureAdMultipleOrgs)
            .WithInstanceDiscovery(false).WithHttpClientFactory(handler).Build();
        var app = App(global);
        using var discovery = new MicrosoftSignIn.TokenCacheState(app.UserTokenCache, Cache(user));
        var account = Assert.Single(await app.GetAccountsAsync());
        var tenant = Guid.Parse(ResourceTenant);
        var result = await MicrosoftDiscovery.ForAccountAsync(app, MicrosoftDiscovery.Scope, account, tenant, default);
        Assert.Equal("synthetic-discovery", result.AccessToken);
        var seed = discovery.SignInOnly();
        Assert.NotNull(seed);
        Assert.DoesNotContain("synthetic-discovery", System.Text.Encoding.UTF8.GetString(seed));

        var resource = App(environment);
        using var state = new MicrosoftSignIn.TokenCacheState(resource.UserTokenCache, seed);
        var next = await MicrosoftDiscovery.ForAccountAsync(resource, Scope, result.Account, tenant, default);
        Assert.Equal("synthetic-access", next.AccessToken);
        Assert.Equal(account.HomeAccountId.Identifier, next.Account.HomeAccountId.Identifier);
        state.Transfer(bytes =>
        {
            var persisted = System.Text.Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain("synthetic-discovery", persisted);
            Assert.Contains("synthetic-access", persisted);
        });
        Assert.Equal(1, global.Requests);
        Assert.Equal(1, environment.Requests);
    }

    [Fact]
    public async Task ProtectedRenewedMsalCacheCanBeReopenedWithoutAnotherRequest()
    {
        var user = Guid.NewGuid();
        using var endpoint = new Renewal(user);
        IPublicClientApplication App() => PublicClientApplicationBuilder.Create(ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, Guid.Parse(ResourceTenant))
            .WithInstanceDiscovery(false).WithHttpClientFactory(endpoint).Build();
        byte[]? renewed = null;
        var silent = 0;
        Task<AuthenticationResult> Read(byte[]? bytes) => MicrosoftSignIn.SignInAsync(App, (app, account) =>
        {
            Assert.NotNull(account);
            return app.AcquireTokenSilent([Scope], account).ExecuteAsync();
        }, bytes, default, output => renewed = output, () => silent++);

        var first = await Read(Cache(user));
        Assert.Equal("synthetic-access", first.AccessToken);
        Assert.NotNull(renewed);
        var profile = new DesktopProfile(new Uri(Origin), Guid.Parse(ResourceTenant), Guid.NewGuid(),
            Guid.Parse(ClientId), Guid.Empty);
        var caller = Guid.NewGuid();
        var saved = new SavedTarget(Guid.NewGuid(), Guid.NewGuid(), profile, true,
            SavedSignIn.Protect(profile, caller, renewed));
        var second = await Read(SavedSignIn.Cache(saved, out var expectedUser));
        Assert.Equal(caller, expectedUser);
        Assert.Equal("synthetic-access", second.AccessToken);
        Assert.Equal(2, silent);
        Assert.Equal(1, endpoint.Requests);
    }

    [Fact]
    public async Task OnlyTheOneRememberedGuestCanBeReusedSilently()
    {
        var user = Guid.NewGuid();
        var initial = Cache(user);
        byte[]? emitted = null;
        var silent = false;
        var result = await MicrosoftSignIn.SignInAsync(Create, (_, account) =>
        {
            Assert.Equal($"{user:D}.{HomeTenant}", account?.HomeAccountId.Identifier);
            return Task.FromResult(Result(account));
        }, initial, default, bytes => emitted = bytes, () => silent = true);

        Assert.True(silent);
        Assert.Equal(ResourceTenant, result.TenantId);
        Assert.NotSame(initial, emitted);
        Assert.Equal(Cache(user), emitted);
        Assert.Equal(Cache(user), initial);
    }

    [Theory]
    [InlineData("explicit")]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("malformed")]
    [InlineData("bad-account")]
    [InlineData("bad-format")]
    [InlineData("multiple")]
    public async Task AmbiguousOrMissingCacheAlwaysOpensACleanAccountPicker(string reason)
    {
        byte[]? input = reason switch
        {
            "explicit" => null,
            "missing" => [],
            "empty" => Cache(),
            "malformed" => "invalid"u8.ToArray(),
            "bad-account" => """{"Account":{"bad":null}}"""u8.ToArray(),
            "bad-format" => """{"RefreshToken":true}"""u8.ToArray(),
            _ => Cache(Guid.NewGuid(), Guid.NewGuid())
        };
        var prompts = 0;
        await MicrosoftSignIn.SignInAsync(Create, async (client, account) =>
        {
            Assert.Null(account);
            Assert.Empty(await client.GetAccountsAsync());
            prompts++;
            return Result(null);
        }, input, default, _ => Assert.Fail("Forwarded the old cache."), () => Assert.Fail("Unexpected reuse."));
        Assert.Equal(1, prompts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChallengeOrUnexpectedIdentityCannotContaminateTheNewSession(bool challenge)
    {
        IPublicClientApplication? previous = null;
        var prompts = 0;
        await MicrosoftSignIn.SignInAsync(Create, async (client, account) =>
        {
            if (account != null)
            {
                previous = client;
                if (challenge) throw new MsalUiRequiredException("interaction_required", "Sign in again.");
                return Result(null);
            }

            Assert.NotNull(previous);
            Assert.NotSame(previous, client);
            Assert.Empty(await client.GetAccountsAsync());
            prompts++;
            return Result(null);
        }, Cache(Guid.NewGuid()), default, _ => Assert.Fail("Forwarded the old cache."),
            () => Assert.Fail("Unexpected reuse."));
        Assert.Equal(1, prompts);
    }

    [Fact]
    public async Task CancellationAfterSilentReadCannotPublishOrOpenAPicker()
    {
        using var cts = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MicrosoftSignIn.SignInAsync(Create,
            (_, account) =>
            {
                Assert.NotNull(account);
                cts.Cancel();
                return Task.FromResult(Result(account));
            }, Cache(Guid.NewGuid()), cts.Token, _ => Assert.Fail("Published a canceled cache."),
            () => Assert.Fail("Published a canceled identity.")));
    }

    [Fact]
    public async Task FailedPersistenceClearsTheTransferredBuffer()
    {
        byte[]? staged = null;
        await Assert.ThrowsAsync<IOException>(() => MicrosoftSignIn.SignInAsync(Create,
            (_, account) => Task.FromResult(Result(account)), Cache(Guid.NewGuid()), default,
            bytes =>
            {
                staged = bytes;
                throw new IOException();
            }, null));
        Assert.NotNull(staged);
        Assert.NotEmpty(staged);
        Assert.All(staged, b => Assert.Equal(0, b));
    }
}
