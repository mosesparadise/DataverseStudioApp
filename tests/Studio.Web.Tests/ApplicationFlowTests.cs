using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

public sealed partial class InvestigationTests
{
    private ApplicationStore? _store;
    private readonly TestApplications _tokens = new();
    private readonly Guid _client = Guid.NewGuid();

    private Workspace ApplicationTab()
    {
        _config["Studio:Origin"] = "https://localhost:7243";
        _config[Grant] = "Detail";
        _store = new ApplicationStore(new EphemeralDataProtectionProvider(), _config);
        var settings = new StudioSettings("https://localhost:7243",
            new Registration(Guid.NewGuid(), _ownerCert, "/owner"),
            new Registration(Guid.NewGuid(), _connectorCert, "/connector"));
        _sessions.Dispose();
        _sessions = new StudioSessions(_clock, _cards, new DataverseClient(_http), _config, settings, _store, _tokens);
        return Tab();
    }

    private ApplicationRequest Direct(bool remember = false) => new(_service.Guest.TenantId, Resource, _client,
        "Sales diagnostics", new("secret", "private-test-marker"), remember);

    [Fact]
    public async Task Signed_in_http_client_can_verify_confirm_and_read_under_a_new_scope()
    {
        var applications = Directory.CreateDirectory(Path.Combine(_directory.FullName, "applications"));
        ApplicationStore.Provision(applications.FullName);
        using var initial = new BoundaryServer();
        using var factory = initial.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Studio:Applications:Enabled", "true")
                .UseSetting("Studio:Applications:Directory", applications.FullName)
                .UseSetting("Studio:CardDirectory", _directory.FullName)
                .ConfigureServices(services =>
                {
                    services.AddSingleton(new StudioSettings(BoundaryServer.Origin,
                        new Registration(Guid.NewGuid(), _ownerCert, "/owner"),
                        new Registration(Guid.NewGuid(), _connectorCert, "/connector")));
                    services.AddSingleton<IApplicationTokens>(_tokens);
                    services.AddSingleton(new DataverseClient(_http));
                });
        });
        using var browser = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new(BoundaryServer.Origin) });
        var context = Context(null);
        browser.DefaultRequestHeaders.Add("X-Studio-Tab", context.Request.Headers["X-Studio-Tab"].ToString());
        browser.DefaultRequestHeaders.Add("Origin", BoundaryServer.Origin);
        const string session = "/api/v1/session", verify = "/api/v1/applications/verify";
        using var bootstrap = await browser.GetAsync(session);
        var csrf = (await bootstrap.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("csrf").GetString()!;
        context.Request.Headers.Cookie = bootstrap.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        // Seed an owner only inside the test process. All subsequent requests use the real session boundary.
        factory.Services.GetRequiredService<StudioSessions>().Resolve(context, bootstrap: true).Browser.Owner = _owner;
        using var noCsrf = await browser.PostAsJsonAsync(verify, Direct());
        Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);
        browser.DefaultRequestHeaders.Add("X-CSRF", csrf);
        StringContent Body(string json) => new(json, Encoding.UTF8, "application/json");
        using var extra = await browser.PostAsync(verify, Body("{\"credential\":{},\"unexpected\":true}"));
        Assert.Equal(HttpStatusCode.BadRequest, extra.StatusCode);
        using var oversized = await browser.PostAsync(verify, Body(new string(' ', 384 * 1024 + 1)));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversized.StatusCode);
        Assert.Empty(_tokens.Issued);
        using var response = await browser.PostAsync(verify, Body(JsonSerializer.Serialize(Direct(), JsonSerializerOptions.Web)));
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, text);
        Assert.DoesNotContain("private-test-marker", text);
        var proposed = JsonSerializer.Deserialize<JsonElement>(text);
        var state = await browser.GetFromJsonAsync<JsonElement>(session);
        var id = state.GetProperty("pending").GetProperty("verified").GetProperty("id").GetGuid();
        Assert.Equal(id, proposed.GetProperty("id").GetGuid());
        Assert.False(state.GetProperty("applications").GetProperty("remember").GetBoolean());
        using var opened = await browser.PostAsJsonAsync("/api/v1/environments/open", new { id });
        Assert.Equal(HttpStatusCode.NoContent, opened.StatusCode);
        var active = (await browser.GetFromJsonAsync<JsonElement>(session)).GetProperty("active");
        Assert.Equal("direct", active.GetProperty("method").GetString());
        browser.DefaultRequestHeaders.Add("X-Studio-Scope", active.GetProperty("scope").GetString());
        using var result = await browser.PostAsJsonAsync("/api/v1/traces/search", new { requestId = _service.Request });
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Single((await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rows").EnumerateArray());
    }

    [Fact]
    public void Microsoft_only_cards_can_be_forgotten_without_creating_a_disabled_application_store()
    {
        _config["Studio:Applications:Enabled"] = "false";
        var protection = new EphemeralDataProtectionProvider();
        var cards = new EnvironmentCards(protection, _config);
        var verified = new VerifiedEnvironment(new DataverseEnvironment(_service.Guest.TenantId, Guid.NewGuid(),
            "dev", "Sales", new Uri(Resource), new Uri(Api)), _service.User, "unknown");
        var card = cards.Save(_owner, _service.Guest, verified, null);
        var cleanup = new DisabledApplicationCleanup(protection, _config);
        Assert.False(card.PersonalCredentialHistory);
        cleanup.Forget(_owner, card);
        Assert.False(Directory.Exists(ApplicationStore.DirectoryFor(_config)));
        Assert.Equal(503, Assert.Throws<StudioError>(() =>
            cleanup.Forget(_owner, card with { PersonalCredentialHistory = true })).Status);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabled_startup_forgets_a_former_application_or_keeps_the_card_if_cleanup_fails(bool missing)
    {
        _config["Studio:Origin"] = BoundaryServer.Origin;
        var protection = new EphemeralDataProtectionProvider();
        var cards = new EnvironmentCards(protection, _config);
        var verified = new VerifiedEnvironment(new DataverseEnvironment(_service.Guest.TenantId, Guid.NewGuid(),
            "dev", "Sales", new Uri(Resource), new Uri(Api)), _service.ApplicationUser, "unknown");
        using (var previous = new ApplicationStore(protection, _config))
        {
            var credential = await previous.SaveAsync(_owner, verified, _client, "App",
                new("secret", Secret: "synthetic"), false, 0, Ct);
            var direct = cards.Save(_owner, _owner, verified, null, "direct", credential);
            cards.Save(_owner, _service.Guest, verified with { UserId = _service.User }, direct);
        }
        var saved = Assert.Single(cards.Read(_owner));
        Assert.Null(saved.CredentialId);
        Assert.True(saved.PersonalCredentialHistory);
        var directory = ApplicationStore.DirectoryFor(_config);
        var path = Path.Combine(directory, "applications.db");
        if (missing) File.Move(path, path + ".offline");
        using var initial = new BoundaryServer();
        using var factory = initial.WithWebHostBuilder(builder => builder
            .UseSetting("Studio:Applications:Enabled", "false")
            .UseSetting("Studio:Applications:Directory", directory)
            .UseSetting("Studio:CardDirectory", _directory.FullName)
            .ConfigureServices(services => services.AddSingleton<IDataProtectionProvider>(protection)));
        Assert.Null(factory.Services.GetService<ApplicationStore>());
        Assert.Null(factory.Services.GetService<IApplicationTokens>());
        var sessions = factory.Services.GetRequiredService<StudioSessions>();
        var tab = sessions.Resolve(Context(null), bootstrap: true);
        tab.Browser.Owner = _owner;
        if (missing)
        {
            Assert.Equal(503, Assert.Throws<StudioError>(() => sessions.Forget(tab, saved.Id)).Status);
            Assert.Equal(saved, Assert.Single(cards.Read(_owner)));
            Assert.False(File.Exists(path));
            File.Move(path + ".offline", path);
        }
        sessions.Forget(tab, saved.Id);
        Assert.Empty(cards.Read(_owner));
        using var resumed = new ApplicationStore(protection, _config);
        Assert.Empty(resumed.Personal(_owner));
    }

    [Fact]
    public async Task Direct_access_verifies_before_save_without_discovery_and_disconnect_releases_credential()
    {
        var tab = ApplicationTab();
        var review = await _sessions.VerifyApplicationAsync(tab, Direct(), Ct);
        Assert.Equal("direct", review.Method);
        Assert.Equal(_client, review.ClientId);
        Assert.Empty(_cards.Read(_owner));
        Assert.DoesNotContain("private-test-marker", JsonSerializer.Serialize(_sessions.Describe(tab)));
        await _sessions.ActivateAsync(tab, review.Id, Ct);
        var active = Assert.IsType<ActiveScope>(tab.Active);
        Assert.Equal(_service.ApplicationUser, active.Verified.UserId);
        await Reject("stale_scope", () => _sessions.ActivateAsync(tab, review.Id, Ct));
        var page = await _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request), Ct);
        Assert.Null(Assert.Single(page.Rows).HasException);
        Assert.Equal(0, _service.Discoveries);
        Assert.Empty(_store!.List(tab.Owner));
        _sessions.Cancel(tab, true);
        Assert.True(Assert.Single(_tokens.Issued).Disposed);
        Assert.Null(Assert.Single(_cards.Read(tab.Owner)).CredentialId);
    }

    [Fact]
    public async Task Sign_out_disposes_active_and_pending_applications_across_the_session()
    {
        var first = ApplicationTab();
        var second = Tab(first.Browser.Id);
        var active = await OpenApp(first, Direct());
        await _sessions.VerifyApplicationAsync(second, Direct(true), Ct);
        Assert.Equal(2, _tokens.Issued.Count);
        _sessions.Logout(first, Context(first.Browser.Id));
        Assert.All(_tokens.Issued, t => Assert.True(t.Disposed));
        Assert.Null(second.Application);
        Assert.True(active.Revoked.IsCancellationRequested);
        Assert.Empty(_store!.Personal(_owner));
        Assert.Equal("sign_in", Assert.Throws<StudioError>(() => _sessions.Describe(second)).Code);
    }

    [Fact]
    public async Task Confirmed_rotation_retires_the_old_version_and_abandoned_replacement_keeps_it()
    {
        var first = ApplicationTab();
        var active = await OpenApp(first, Direct(true));
        var option = Assert.Single(_store!.Personal(first.Owner));
        var second = Tab(first.Browser.Id);
        var replace = Direct(true) with { Id = active.CardId, Intent = "switch" };
        var candidate = await _sessions.VerifyApplicationAsync(second, replace, Ct);
        Assert.True(second.Application!.Replacing);
        Assert.True(_store.IsCurrent(first.Owner, option.Id, option.Revision));
        _sessions.Cancel(second);
        await Reject("stale_scope", () => _sessions.ActivateAsync(second, candidate.Id, Ct));
        Assert.Same(active, first.Active);
        Assert.True(_store.IsCurrent(first.Owner, option.Id, option.Revision));
        var fresh = await OpenApp(second, replace);
        Assert.False(_store.IsCurrent(first.Owner, option.Id, option.Revision));
        Assert.Null(first.Active);
        Assert.True(active.Revoked.IsCancellationRequested);
        Assert.True(_tokens.Issued[0].Disposed);
        Assert.Equal(active.CardId, fresh.CardId);
        Assert.Equal(option.Revision + 1, fresh.Application!.Version);
        _sessions.Forget(second, fresh.CardId);
        Assert.Empty(_store.Personal(second.Owner));
        Assert.Empty(_cards.Read(second.Owner));
        Assert.Null(second.Active);
    }

    [Fact]
    public async Task A_fresh_search_removes_the_previous_switch_and_reopen_target()
    {
        var tab = ApplicationTab();
        var active = await OpenApp(tab, Direct());
        await Open(tab, active);
        JsonElement Current() => JsonSerializer.SerializeToElement(_sessions.Describe(tab), JsonSerializerOptions.Web)
            .GetProperty("active").GetProperty("correlationId");
        Assert.Equal(_service.Correlation, Current().GetGuid());
        await _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request), Ct);
        Assert.Equal(JsonValueKind.Null, Current().ValueKind);
        Assert.Null(active.Snapshot);
    }

    [Fact]
    public async Task Cancel_and_expired_review_preserve_the_prior_workspace()
    {
        var tab = ApplicationTab();
        var original = await Connect(tab);
        var request = Direct(true) with { Id = original.CardId, Intent = "switch" };
        var first = await _sessions.VerifyApplicationAsync(tab, request, Ct);
        _sessions.Cancel(tab);
        await Reject("stale_scope", () => _sessions.ActivateAsync(tab, first.Id, Ct));
        var next = await _sessions.VerifyApplicationAsync(tab, request, Ct);
        _clock.Advance(TimeSpan.FromMinutes(3));
        await Reject("stale_scope", () => _sessions.ActivateAsync(tab, next.Id, Ct));
        Assert.Same(original, tab.Active);
        Assert.All(_tokens.Issued, app => Assert.True(app.Disposed));
        Assert.Empty(_store!.List(tab.Owner));
    }

    private async Task<ActiveScope> OpenApp(Workspace tab, ApplicationRequest request)
    {
        var review = await _sessions.VerifyApplicationAsync(tab, request, Ct);
        await _sessions.ActivateAsync(tab, review.Id, Ct);
        return Assert.IsType<ActiveScope>(tab.Active);
    }

    [Theory]
    [InlineData("Enabled")]
    [InlineData("Methods:direct")]
    [InlineData("Credentials:secret")]
    [InlineData("Environments")]
    [InlineData("PilotOnly")]
    public async Task Rollback_blocks_new_app_reads_without_affecting_Microsoft_access(string flag)
    {
        var tab = ApplicationTab();
        var app = await OpenApp(tab, Direct());
        var human = Tab();
        var delegated = await Connect(human);
        var target = app.Verified.Environment;
        if (flag == "Environments") flag += $":{target.TenantId:D}:{target.OrganizationId:D}";
        _config["Studio:Applications:" + flag] = flag == "PilotOnly" ? "true" : "false";
        var probes = _service.Probes;
        await Reject("stale_scope", () => _sessions.SearchAsync(tab, app.Handle, new(RequestId: _service.Request), Ct));
        Assert.Null(tab.Active);
        await Reject("application_forbidden", () => _sessions.VerifyApplicationAsync(tab, Direct(), Ct));
        Assert.Equal(probes, _service.Probes);
        Assert.Single((await _sessions.SearchAsync(human, delegated.Handle, new(RequestId: _service.Request), Ct)).Rows);
    }

    [Fact]
    public async Task Unreadable_policy_storage_blocks_application_access_but_keeps_the_personal_session()
    {
        var tab = ApplicationTab();
        var active = await OpenApp(tab, Direct());
        var human = Tab();
        var delegated = await Connect(human);
        var db = Path.Combine(_directory.FullName, "applications", "applications.db");
        Assert.True(File.Exists(db));
        File.WriteAllBytes(db, new byte[256]);
        await Reject("stale_scope", () => _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request), Ct));
        var state = JsonSerializer.SerializeToElement(_sessions.Describe(human), JsonSerializerOptions.Web);
        Assert.Equal(delegated.Handle, state.GetProperty("active").GetProperty("scope").GetString());
        Assert.False(state.GetProperty("applications").GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task One_card_supports_two_callers_and_reconnect_pins_the_interrupted_one()
    {
        var first = ApplicationTab();
        var app = await OpenApp(first, Direct(true));
        var option = Assert.Single(_store!.List(first.Owner));
        var second = Tab(first.Browser.Id);
        var human = await Connect(second);
        Assert.Equal(app.CardId, human.CardId);
        Assert.Equal("microsoft", Assert.Single(_cards.Read(_owner)).Method);
        var view = await Open(first, app);
        var snapshot = view.GetProperty("snapshotId").GetString()!;
        var detail = await _sessions.DetailAsync(first, app.Handle, new(snapshot, _service.Child, "messageblock"), Ct);
        Assert.Equal("HTTP 422\n[redacted]", detail.Text);
        _service.Forbidden = true;
        await Reject("forbidden", () => _sessions.SearchAsync(first, app.Handle, new(RequestId: _service.Request), Ct));
        Assert.Null(first.Active);
        Assert.Same(human, second.Active);
        Assert.Throws<StudioError>(() => _sessions.Begin(first, new(Id: app.CardId, Intent: "reconnect")));
        await Reject("stale_scope", () => _sessions.VerifyApplicationAsync(first, Direct() with
            { Id = app.CardId, Intent = "reconnect" }, Ct));
        _service.Forbidden = false;
        var fresh = await OpenApp(first, new(OptionId: option.Id, Id: app.CardId, Intent: "reconnect"));
        Assert.NotEqual(app.Handle, fresh.Handle);
        Assert.Null(fresh.Snapshot);
        await Reject("stale_scope", () => _sessions.DetailAsync(first, fresh.Handle,
            new(snapshot, _service.Child, "messageblock"), Ct));
        await _sessions.ForgetApplicationAsync(first, option.Id, Ct);
        Assert.Null(first.Active);
        Assert.Same(human, second.Active);
        Assert.Null(Assert.Single(_cards.Read(_owner)).CredentialId);
        Assert.Empty(_store.List(first.Owner));
        Assert.All(_tokens.Issued, t => Assert.True(t.Disposed));
    }

    [Fact]
    public async Task Human_admin_is_rechecked_at_share_and_a_grant_is_required_to_read()
    {
        var admin = ApplicationTab();
        var human = await Connect(admin);
        var target = human.Verified.Environment;
        var tenant = target.TenantId;
        var org = target.OrganizationId;
        var enroll = Direct() with { Shared = true, Id = human.CardId, Intent = "switch", Revision = 0 };
        await Reject("application_forbidden", () => _sessions.VerifyApplicationAsync(admin, enroll, Ct));
        Assert.Empty(_tokens.Issued);
        _service.Administrator = true;
        var review = await _sessions.VerifyApplicationAsync(admin, enroll, Ct);
        await Reject("stale_scope", () => _sessions.ActivateAsync(admin, review.Id, Ct));
        _service.Administrator = false;
        await Reject("application_forbidden", () => _sessions.OpenApplicationAsync(admin, review.Id, true, Ct));
        Assert.Empty(_store!.Describe(admin.Owner, tenant, org, true).Applications);
        Assert.Same(human, admin.Active);
        _service.Administrator = true;
        review = await _sessions.VerifyApplicationAsync(admin, enroll, Ct);
        await _sessions.OpenApplicationAsync(admin, review.Id, true, Ct);
        Assert.Same(human, admin.Active);
        var listing = Assert.Single(_store.Describe(admin.Owner, tenant, org, true).Applications);
        Assert.Empty(_store.List(admin.Owner));
        await Reject("application_forbidden", () =>
            _sessions.VerifyApplicationAsync(admin, new(OptionId: listing.Id), Ct));
        var appTab = Tab();
        await OpenApp(appTab, Direct());
        var before = _service.Proofs;
        await Reject("application_forbidden", () => _sessions.ManageAsync(appTab, tenant, org, null, Ct));
        Assert.Equal(before, _service.Proofs);
    }

    [Fact]
    public async Task Policy_and_grant_changes_revoke_in_flight_detail_and_cover_direct_access()
    {
        var admin = ApplicationTab();
        _service.Administrator = true;
        var human = await Connect(admin);
        var target = human.Verified.Environment;
        var tenant = target.TenantId;
        var org = target.OrganizationId;
        var review = await _sessions.VerifyApplicationAsync(admin, Direct() with
            { Shared = true, Id = human.CardId, Intent = "switch", Revision = 0 }, Ct);
        await _sessions.OpenApplicationAsync(admin, review.Id, true, Ct);
        var agent = Tab();
        agent.Browser.Owner = new(Guid.NewGuid(), Guid.NewGuid(), "Studio owner");
        var person = agent.Owner;
        long Revision() => _store!.Describe(admin.Owner, tenant, org, true).Revision;
        Task Manage(ApplicationChange change) => _sessions.ManageAsync(admin, tenant, org, change, Ct);
        await Manage(new("grant", Revision(), _client, person.TenantId, person.ObjectId, "Detail"));
        var assigned = new ApplicationRequest(OptionId: Assert.Single(_store!.List(person)).Id);
        var active = await OpenApp(agent, assigned);
        Assert.Equal("assigned", active.Application!.Method);
        await Open(agent, active);
        _service.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var detail = _sessions.DetailAsync(agent, active.Handle,
            new(active.Snapshot!.Id, _service.Anchor, "messageblock"), Ct);
        await _service.Pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Manage(new("grant", Revision(), _client, person.TenantId, person.ObjectId, "Metadata"));
        await Reject("stale_scope", () => detail.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(agent.Active);
        Assert.True(active.Revoked.IsCancellationRequested);
        var direct = await OpenApp(agent, Direct(true));
        await Reject("policy", () => _sessions.SearchAsync(agent, direct.Handle, new(RequestId: _service.Request, Classify: true), Ct));
        var pending = await _sessions.VerifyApplicationAsync(agent, Direct(), Ct);
        await Manage(new("policy", Revision(), AssignedOnly: true));
        Assert.Null(agent.Active);
        await Reject("stale_scope", () => _sessions.ActivateAsync(agent, pending.Id, Ct));
        var probes = _service.Probes;
        await Reject("application_forbidden", () => _sessions.VerifyApplicationAsync(agent, Direct(), Ct));
        Assert.Equal(probes, _service.Probes);
        var metadata = await OpenApp(agent, assigned);
        Assert.Equal("Metadata", metadata.Application!.Level);
        Assert.Null(Assert.Single((await _sessions.SearchAsync(agent, metadata.Handle, new(RequestId: _service.Request), Ct)).Rows).HasException);
        await Manage(new("revoke", Revision(), _client, person.TenantId, person.ObjectId));
        Assert.Null(agent.Active);
        Assert.Empty(_store.List(person));
        Assert.Same(human, admin.Active);
    }

    private sealed class TestApplications : IApplicationTokens
    {
        public List<TestToken> Issued { get; } = [];
        public IDelegation Create(Identity owner, Guid tenant, Guid client, Uri origin, ApplicationCredential credential, bool shared)
        {
            Assert.Equal(new Uri(Resource), origin);
            Assert.Equal("private-test-marker", credential.Secret);
            var result = new TestToken(new(tenant, client, "Test app"));
            Issued.Add(result);
            return result;
        }
    }

    private sealed class TestToken(Identity account) : IDelegation, IDisposable
    {
        public Identity Account => account;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
        public Task<string> AccessAsync(Uri origin, CancellationToken ct)
        {
            Assert.False(Disposed);
            Assert.Equal(new Uri(Resource), origin);
            return Task.FromResult("application-only");
        }
    }
}
