using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

// Both OIDC schemes, data-protected state, nonce cookies, certificate redemption and silent token acquisition
// run in-process. Only the issuer's signing key, metadata and upstream HTTP responses are test fixtures.
public sealed class SignInTests : IDisposable
{
    private readonly DirectoryInfo cards = Directory.CreateTempSubdirectory("studio-signin-");
    private readonly Authority authority = new();
    private readonly WebApplicationFactory<Program> server;
    private readonly HttpClient browser;
    private readonly StudioSettings settings;

    public SignInTests()
    {
        settings = new(BoundaryServer.Origin, Client("studio"), Client("connector"));
        server = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Testing").UseSetting("Studio:CardDirectory", cards.FullName);
            host.ConfigureServices(services =>
            {
                services.AddDataProtection().UseEphemeralDataProtectionProvider();
                services.AddSingleton(settings);
                services.AddSingleton(new DataverseClient(authority.GetHttpClient()));
                services.AddAuthentication()
                    .AddOpenIdConnect("Owner", o => Configure(o, settings.Owner!, false))
                    .AddOpenIdConnect("Connector", o => Configure(o, settings.Connector!, true));
            });
        });
        browser = server.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new(BoundaryServer.Origin), AllowAutoRedirect = false, HandleCookies = true });
        browser.DefaultRequestHeaders.Add("X-Studio-Tab", Guid.NewGuid().ToString());
    }

    private static Registration Client(string role)
    {
        using var key = RSA.Create(2048);
        var csr = new CertificateRequest($"CN={role}.invalid", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return new(Guid.NewGuid(), csr.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1)),
            "/signin-" + role);
    }

    private void Configure(OpenIdConnectOptions options, Registration client, bool connector)
    {
        StudioAuth.Configure(options, settings, client, connector, authority);
        options.Configuration = new OpenIdConnectConfiguration
        {
            AuthorizationEndpoint = "https://login.microsoftonline.com/organizations/oauth2/v2.0/authorize",
            TokenEndpoint = "https://login.microsoftonline.com/organizations/oauth2/v2.0/token",
            Issuer = authority.Issuer(connector),
            SigningKeys = { authority.Key }
        };
        options.TokenValidationParameters.IssuerValidator = (issuer, _, _) =>
            issuer == authority.Issuer(connector) ? issuer : throw new SecurityTokenInvalidIssuerException();
        var failure = options.Events.OnRemoteFailure;
        options.Events.OnRemoteFailure = async c =>
        {
            authority.Failure = c.Failure;
            await failure(c);
        };
    }

    private async Task<JsonElement> Session()
    {
        var state = await browser.GetFromJsonAsync<JsonElement>("/api/v1/session");
        browser.DefaultRequestHeaders.Remove("X-CSRF");
        browser.DefaultRequestHeaders.Add("X-CSRF", state.GetProperty("csrf").GetString());
        return state;
    }

    private async Task Challenge(bool connector, bool invalidNonce = false)
    {
        var client = connector ? settings.Connector! : settings.Owner!;
        using var start = connector
            ? await browser.PostAsJsonAsync("/api/v1/environments/begin", new { tenantId = authority.Customer })
            : await browser.PostAsJsonAsync("/api/v1/auth/login", new { });
        start.EnsureSuccessStatusCode();
        var route = (await start.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirect").GetString();
        using var response = await browser.GetAsync(route);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var url = response.Headers.Location!;
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("login.microsoftonline.com", url.Host);
        Assert.Equal("/" + (connector ? authority.Customer.ToString() : "organizations") + "/oauth2/v2.0/authorize", url.AbsolutePath);
        Assert.Equal(client.ClientId.ToString(), query["client_id"].ToString());
        Assert.Equal(BoundaryServer.Origin + client.Callback, query["redirect_uri"].ToString());
        Assert.Equal("S256", query["code_challenge_method"].ToString());
        Assert.Equal(connector, query["scope"].ToString().Contains("offline_access"));
        Assert.Equal(connector, query["scope"].ToString().Contains(StudioAuth.Scope(StudioAuth.Discovery)));
        authority.Nonce = invalidNonce ? "wrong" : query["nonce"].ToString();
        authority.Proof = query["code_challenge"].ToString();
        authority.Client = client;
        authority.Connector = connector;
        using var callback = await browser.PostAsync(client.Callback, new FormUrlEncodedContent(new Dictionary<string, string>
        { ["code"] = "synthetic-code", ["state"] = query["state"].ToString() }));
        if (!invalidNonce) Assert.True(authority.Failure == null, authority.Failure?.ToString());
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.Equal("/", callback.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Signed_owner_and_customer_callbacks_use_separate_applications_and_distinct_resource_tokens()
    {
        Assert.False((await Session()).GetProperty("authenticated").GetBoolean());
        await Challenge(false);
        var signedIn = await Session();
        Assert.True(signedIn.GetProperty("authenticated").GetBoolean(), signedIn.GetProperty("error").GetString());
        await Challenge(true);
        var state = await Session();
        Assert.True(state.GetProperty("error").ValueKind == JsonValueKind.Null, state.GetProperty("error").GetString());
        Assert.Equal(authority.Home, state.GetProperty("owner").GetProperty("tenantId").GetGuid());
        var pending = state.GetProperty("pending");
        Assert.Equal(authority.Customer, pending.GetProperty("tenantId").GetGuid());
        var choice = pending.GetProperty("choices")[0].GetProperty("id").GetGuid();
        using var verify = await browser.PostAsJsonAsync("/api/v1/environments/verify", new { id = choice });
        Assert.True(verify.IsSuccessStatusCode, await verify.Content.ReadAsStringAsync());
        Assert.True(authority.OrgTokenUsed);
        Assert.Equal(2, authority.ProofsVerified);
        var reviewed = await Session();
        Assert.Equal(JsonValueKind.Null, reviewed.GetProperty("active").ValueKind);
        Assert.Equal("Customer", reviewed.GetProperty("pending").GetProperty("verified").GetProperty("name").GetString());
        Assert.DoesNotContain("test-access-", reviewed.GetRawText());
        var receipt = reviewed.GetProperty("pending").GetProperty("verified").GetProperty("id").GetGuid();
        using var activate = await browser.PostAsJsonAsync("/api/v1/environments/open", new { id = receipt });
        Assert.Equal(HttpStatusCode.NoContent, activate.StatusCode);
        var active = await Session();
        Assert.Single(cards.EnumerateFiles());
        var end = DateTimeOffset.UtcNow;
        var criteria = new { from = end.AddDays(-30), to = end };
        using var unscoped = await browser.PostAsJsonAsync("/api/v1/traces/search", criteria);
        Assert.Equal(HttpStatusCode.Conflict, unscoped.StatusCode);
        browser.DefaultRequestHeaders.Add("X-Studio-Scope", active.GetProperty("active").GetProperty("scope").GetString());
        using var excessive = await browser.PostAsJsonAsync("/api/v1/traces/search", new { from = end.AddDays(-367), to = end });
        Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
        var error = await excessive.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_query", error.GetProperty("code").GetString());
        Assert.Contains("366 days", error.GetProperty("message").GetString());
        using var search = await browser.PostAsJsonAsync("/api/v1/traces/search", criteria);
        search.EnsureSuccessStatusCode();
        var first = (await search.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rows")[0];
        Assert.Equal(authority.Correlation, first.GetProperty("correlationId").GetGuid());
        using var open = await browser.PostAsJsonAsync("/api/v1/traces/open", new { correlationId = authority.Correlation });
        open.EnsureSuccessStatusCode();
        var investigation = await open.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, investigation.GetProperty("operations").GetArrayLength());
        Assert.Equal(2, investigation.GetProperty("metrics").GetProperty("maxDepth").GetInt32());
        Assert.DoesNotContain("test-access-", investigation.GetRawText());
        using var logout = await browser.PostAsJsonAsync("/api/v1/auth/logout", new { });
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var expired = await browser.PostAsJsonAsync("/api/v1/traces/search", criteria);
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task A_signed_token_with_the_wrong_nonce_cannot_establish_a_session()
    {
        await Session();
        await Challenge(false, true);
        Assert.NotNull(authority.Failure);
        Assert.False((await Session()).GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Consent_denial_preserves_owner_and_never_echoes_provider_diagnostics()
    {
        await Session();
        await Challenge(false);
        await Session();
        using var begin = await browser.PostAsJsonAsync("/api/v1/environments/begin", new { tenantId = authority.Customer });
        var route = (await begin.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("redirect").GetString();
        using var challenge = await browser.GetAsync(route);
        var state = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query)["state"].ToString();
        using var callback = await browser.PostAsync(settings.Connector!.Callback,
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["state"] = state,
                ["error"] = "access_denied",
                ["error_description"] = "sensitive-provider-text"
            }));
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var session = await Session();
        Assert.True(session.GetProperty("authenticated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("pending").ValueKind);
        Assert.Equal(JsonValueKind.Null, session.GetProperty("active").ValueKind);
        Assert.DoesNotContain("sensitive-provider-text", session.GetRawText());
        Assert.NotNull(session.GetProperty("error").GetString());
    }

    public void Dispose()
    {
        browser.Dispose();
        server.Dispose();
        settings.Owner!.Certificate.Dispose();
        settings.Connector!.Certificate.Dispose();
        authority.Dispose();
        foreach (var file in cards.EnumerateFiles()) file.Delete();
        cards.Delete();
    }

    private sealed class Authority : HttpMessageHandler, IMsalHttpClientFactory
    {
        public Guid Home { get; } = Guid.NewGuid();
        public Guid Customer { get; } = Guid.NewGuid();
        public Guid Correlation { get; } = Guid.NewGuid();
        private readonly Guid user = Guid.NewGuid();
        private readonly Guid trace = Guid.NewGuid();
        private readonly Guid organization = Guid.NewGuid();
        private readonly Guid account = Guid.NewGuid();
        public RsaSecurityKey Key { get; } = new(RSA.Create(2048)) { KeyId = "fixture-key" };
        public bool Connector { get; set; }
        public string? Proof { get; set; }
        public string? Nonce { get; set; }
        public Registration? Client { get; set; }
        public int ProofsVerified { get; private set; }
        public bool OrgTokenUsed { get; private set; }
        public Exception? Failure { get; set; }
        public HttpClient GetHttpClient() => new(this, false);
        public string Issuer(bool connector) => $"https://login.microsoftonline.com/{(connector ? Customer : Home)}/v2.0";

        private static HttpResponseMessage Reply(object data) => new(HttpStatusCode.OK) { Content = JsonContent.Create(data, options: JsonSerializerOptions.Default) };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            var uri = request.RequestUri!;
            if (uri.Host == "globaldisco.crm.dynamics.com")
            {
                Assert.Equal("test-access-discovery", request.Headers.Authorization?.Parameter);
                return Reply(new
                {
                    value = new[] { new { Id = organization, TenantId = Customer, State = 0,
                    Url = "https://demo.crm.dynamics.com", ApiUrl = "https://demo.api.crm.dynamics.com", FriendlyName = "Customer" } }
                });
            }
            if (uri.Host == "demo.api.crm.dynamics.com")
            {
                Assert.Equal("test-access-org", request.Headers.Authorization?.Parameter);
                OrgTokenUsed = true;
                if (uri.AbsolutePath.EndsWith("WhoAmI")) return Reply(new { OrganizationId = organization, UserId = user });
                if (uri.Query.Contains("$top=1")) return Reply(new { value = Array.Empty<object>() });
                object Row(Guid id, int depth, string operation) => new
                {
                    organizationid = organization,
                    correlationid = Correlation,
                    plugintracelogid = id,
                    depth,
                    requestid = id,
                    typename = "Sample." + operation,
                    messagename = operation,
                    primaryentity = "account",
                    mode = 0,
                    operationtype = 1,
                    performanceexecutionduration = 100 / depth
                };
                var rows = new List<object> { Row(trace, 1, "Update") };
                if (uri.Query.Contains("correlationid%20eq")) rows.Add(Row(Guid.NewGuid(), 2, "Create"));
                return Reply(new { value = rows });
            }
            Assert.Equal("login.microsoftonline.com", uri.Host);
            if (uri.AbsolutePath.EndsWith("/discovery/instance"))
                return Reply(new
                {
                    tenant_discovery_endpoint = "https://login.microsoftonline.com/common/v2.0/.well-known/openid-configuration",
                    metadata = new[] { new { preferred_network = uri.Host, preferred_cache = uri.Host, aliases = new[] { uri.Host } } }
                });
            Assert.EndsWith("/token", uri.AbsolutePath);
            var body = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellation));
            Assert.Equal(Client!.ClientId.ToString(), body["client_id"].ToString());
            Assert.False(string.IsNullOrWhiteSpace(body["client_assertion"]));
            var scopes = body["scope"].ToString();
            var org = scopes.Contains("https://demo.crm.dynamics.com/.default");
            if (!org)
            {
                Assert.Equal("authorization_code", body["grant_type"].ToString());
                Assert.Equal(Proof, Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(body["code_verifier"].ToString()))));
                Assert.Equal(BoundaryServer.Origin + Client.Callback, body["redirect_uri"].ToString());
                Assert.Equal(Connector, scopes.Contains("offline_access"));
                ProofsVerified++;
            }
            else Assert.Equal("refresh_token", body["grant_type"].ToString());
            var tenant = Connector ? Customer : Home;
            var idToken = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer(Connector),
                Audience = Client.ClientId.ToString(),
                SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
                Claims = new Dictionary<string, object>
                {
                    ["nonce"] = Nonce!,
                    ["oid"] = account.ToString(),
                    ["sub"] = account.ToString(),
                    ["tid"] = tenant.ToString(),
                    ["preferred_username"] = "user@fixture.invalid",
                    ["ver"] = "2.0"
                }
            });
            return Reply(new
            {
                token_type = "Bearer",
                expires_in = 3600,
                scope = scopes,
                id_token = idToken,
                access_token = "test-access-" + (org ? "org" : Connector ? "discovery" : "owner"),
                refresh_token = "test-refresh",
                client_info = Base64UrlEncoder.Encode(JsonSerializer.Serialize(new { uid = account, utid = Home }))
            });
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) Key.Rsa.Dispose();
            base.Dispose(disposing);
        }
    }
}
