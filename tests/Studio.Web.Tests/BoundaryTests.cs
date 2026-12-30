using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Studio.Web.Tests;

/// <summary>Exercise the real HTTP pipeline without Entra configuration or external calls.</summary>
public sealed class BoundaryServer : WebApplicationFactory<Program>
{
    public const string Origin = "https://localhost:7243";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing")
            .UseSetting("Studio:Origin", Origin)
            .UseSetting("Studio:Owner:ClientId", "")
            .UseSetting("Studio:Owner:Thumbprint", "")
            .UseSetting("Studio:Connector:ClientId", "")
            .UseSetting("Studio:Connector:Thumbprint", "")
            .ConfigureServices(services => services.AddDataProtection().UseEphemeralDataProtectionProvider());
    }

    public HttpClient Browser(string? tab)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(Origin),
            AllowAutoRedirect = false,
            HandleCookies = true
        });
        if (tab is not null) client.DefaultRequestHeaders.Add("X-Studio-Tab", tab);
        return client;
    }
}

public sealed class BoundaryTests(BoundaryServer server) : IClassFixture<BoundaryServer>
{
    private const string Session = "/api/v1/session";
    private const string Login = "/api/v1/auth/login";

    [Theory]
    [InlineData("verify")]
    [InlineData("share")]
    [InlineData("forget")]
    [InlineData("admin")]
    [InlineData("change")]
    public async Task Application_commands_require_an_authenticated_owner_before_body_processing(string action)
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        var csrf = await StartSession(browser);
        using var response = await Post(browser, $"/api/v1/applications/{action}", new { secret = "fixture-marker" }, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("fixture-marker", await response.Content.ReadAsStringAsync());
    }

    private static async Task<string> StartSession(HttpClient browser)
    {
        using var response = await browser.GetAsync(Session);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return Assert.IsType<string>(json.GetProperty("csrf").GetString());
    }

    private static async Task<HttpResponseMessage> Post(HttpClient browser, string path, object body,
        string? csrf, string origin = BoundaryServer.Origin)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.Add("Origin", origin);
        if (csrf is not null) request.Headers.Add("X-CSRF", csrf);
        return await browser.SendAsync(request);
    }

    [Fact]
    public async Task Anonymous_session_discloses_setup_state_and_has_private_cache_policy()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        using var response = await browser.GetAsync(Session);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("no-referrer", response.Headers.GetValues("Referrer-Policy"));
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(json.GetProperty("configured").GetBoolean());
        Assert.False(json.GetProperty("authenticated").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(json.GetProperty("csrf").GetString()));
    }

    [Fact]
    public async Task Login_without_app_registration_stays_local_and_reports_unavailable()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        var csrf = await StartSession(browser);
        using var response = await Post(browser, Login, new { }, csrf);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Login_rejects_foreign_origin_even_with_matching_cookie_and_csrf()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        var csrf = await StartSession(browser);
        using var response = await Post(browser, Login, new { }, csrf, "https://other.invalid");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Login_rejects_missing_csrf_even_with_matching_cookie_and_origin()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        await StartSession(browser);
        using var response = await Post(browser, Login, new { }, null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Different_browsers_cannot_share_a_csrf_token_even_for_the_same_tab_id()
    {
        var tab = Guid.NewGuid().ToString();
        using var first = server.Browser(tab);
        using var second = server.Browser(tab);
        var firstToken = await StartSession(first);
        await StartSession(second);
        using var response = await Post(second, Login, new { }, firstToken);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Environment_discovery_requires_the_studio_owner()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        var csrf = await StartSession(browser);
        using var response = await Post(browser, "/api/v1/environments/begin", new { tenantId = Guid.NewGuid() }, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task Trace_search_requires_the_studio_owner_before_accepting_filters()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        var csrf = await StartSession(browser);
        using var response = await Post(browser, "/api/v1/traces/search", new { }, csrf);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Missing_or_invalid_tab_is_rejected(string? tab)
    {
        using var browser = server.Browser(tab);
        using var response = await browser.GetAsync(Session);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Session_only_accepts_the_configured_host()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        using var request = new HttpRequestMessage(HttpMethod.Get, Session);
        request.Headers.Host = "other.invalid";
        using var response = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
