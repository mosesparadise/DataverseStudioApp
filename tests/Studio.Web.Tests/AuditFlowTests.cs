using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

public sealed partial class InvestigationTests
{
    private AuditStore PolicyStore()
    {
        _config["Studio:Audit:Directory"] = _directory.FullName;
        return new AuditStore(new EphemeralDataProtectionProvider(), _config, _clock);
    }

    [Fact]
    public async Task AT49_portal_rechecks_tenant_user_admin_and_connection_and_preserves_a_trace_denial()
    {
        using var store = PolicyStore();
        var settings = new StudioSettings("https://studio.invalid", new(Guid.NewGuid(), _ownerCert, "/owner"),
            new(Guid.NewGuid(), _connectorCert, "/connector"));
        _sessions.Dispose();
        _sessions = new(_clock, _cards, new DataverseClient(_http), _config, settings, audits: store);
        _service.Administrator = true;
        _service.Forbidden = true;
        _service.AllowAuditChannel = true;
        var tab = Tab();
        var active = await Connect(tab);
        Assert.False(active.Verified.TraceAccess);
        var target = active.Verified.Environment;
        var cmd = new AuditAdminRequest(target.TenantId, target.OrganizationId, new("enrol", 0, Guid.NewGuid()));
        await Reject("trace_forbidden", () => _sessions.SearchAsync(tab, active.Handle, new(), Ct));
        await Reject("audit_forbidden", () => _sessions.AuditAdminAsync(tab, "", store, cmd, Ct));
        await Reject("audit_forbidden", () => _sessions.AuditAdminAsync(tab, active.Handle, store,
            cmd with {TenantId = tab.Owner.TenantId}, Ct));
        var result = await _sessions.AuditAdminAsync(tab, active.Handle, store, cmd, Ct);
        Assert.True(result.Administrator);
        Assert.Equal(_service.Guest.ObjectId, Assert.Single(result.History).Actor);
        _service.Administrator = false;
        await Reject("audit_forbidden", () => _sessions.AuditAdminAsync(tab, active.Handle, store, cmd, Ct));
    }

    [Fact]
    public async Task AT47_AT50_managed_read_requires_current_operator_grant_protocol_and_scope_before_and_after_dispatch()
    {
        var tab = ApplicationTab();
        _service.AllowAuditChannel = true;
        _service.Administrator = true;
        var human = await Connect(tab);
        var target = human.Verified.Environment;
        var tenant = target.TenantId;
        var org = target.OrganizationId;
        using var store = PolicyStore();
        var person = _service.Guest;
        var tokens = new SyntheticAuditIdentity(person, _clock);
        using var api = new ManagedAudit(tokens, store, _sessions, new DataverseClient(_http), _clock);
        AuditAdminState Admin(AuditCommand cmd) => store.Administer(target, person, true, cmd);
        Admin(new("enrol", 0, Guid.NewGuid()));
        var member = new AuditMember(person.ObjectId, ["read"]);
        var grant = Admin(new("grant", 1, Guid.NewGuid(), Member: member));
        var start = new ManagedRequest(tenant, org, Guid.NewGuid(), 0, Protocol: 1);
        Task<object> Call(string action, ManagedRequest request) => api.ExecuteAsync("synthetic", action, request, Ct);
        await Reject("invalid_request", () => Call("policy", start with {Protocol = 2}));
        var policy = JsonSerializer.SerializeToElement(await Call("policy", start), JsonSerializerOptions.Web);
        Assert.Equal(human.Verified.UserId, policy.GetProperty("userId").GetGuid());
        var query = new AuditQuery(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddHours(1));
        var search = start with {Revision = grant.Revision, Query = query};
        await Reject("audit_revision", () => Call("search", search with {SessionId = Guid.NewGuid()}));
        await Reject("invalid_request", () => Call("search", search with {Query = query with {PageSize = 101}}));
        var page = JsonSerializer.SerializeToElement(await Call("search", search), JsonSerializerOptions.Web);
        Assert.Single(page.GetProperty("rows").EnumerateArray());
        _service.OnAuditPage = () => Admin(new("revoke", grant.Revision, Guid.NewGuid(), Member: member));
        await Reject("audit_forbidden", () => Call("search", search));
        var review = await _sessions.VerifyApplicationAsync(tab, Direct() with
            { Shared = true, Id = human.CardId, Intent = "switch", Revision = 0 }, Ct);
        await _sessions.OpenApplicationAsync(tab, review.Id, true, Ct);
        long Version() => _store!.Describe(tab.Owner, tenant, org, true).Revision;
        Task Assign(string operation) => _sessions.ManageAsync(tab, tenant, org,
            new(operation, Version(), _client, person.TenantId, person.ObjectId, "Detail"), Ct);
        var assigned = start with { ClientId = _client };
        Admin(new("grant", grant.Revision + 1, Guid.NewGuid(), Member: member with {ClientId = _client}));
        await Reject("application_forbidden", () => Call("policy", assigned));
        await Assign("grant");
        policy = JsonSerializer.SerializeToElement(await Call("policy", assigned), JsonSerializerOptions.Web);
        Assert.Equal(_service.ApplicationUser, policy.GetProperty("userId").GetGuid());
        Assert.True(policy.GetProperty("serviceOnly").GetBoolean());
        await Assign("revoke");
        await Reject("application_forbidden", () => Call("policy", assigned));
    }

    [Fact]
    public async Task AT47_managed_api_requires_bearer_and_admin_endpoint_rejects_untrusted_origin()
    {
        _service.AllowAuditChannel = true;
        _service.Administrator = true;
        var connection = await Connect(Tab());
        var target = connection.Verified.Environment;
        using var initial = new BoundaryServer();
        using var factory = initial.WithWebHostBuilder(builder => builder.UseSetting("Studio:Audit:Enabled", "true")
            .UseSetting("Studio:Audit:Directory", _directory.FullName)
            .UseSetting("Studio:CardDirectory", _directory.FullName)
            .ConfigureServices(services =>
            {
                services.AddSingleton<IAuditIdentity>(new SyntheticAuditIdentity(_service.Guest, TimeProvider.System));
                services.AddSingleton(new DataverseClient(_http));
            }));
        using var browser = factory.CreateClient(new() { BaseAddress = new(BoundaryServer.Origin) });
        var context = Context(null);
        browser.DefaultRequestHeaders.Add("X-Studio-Tab", context.Request.Headers["X-Studio-Tab"].ToString());
        using var init = await browser.GetAsync("/api/v1/session");
        var session = await init.Content.ReadFromJsonAsync<JsonElement>();
        context.Request.Headers.Cookie = init.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        var tab = factory.Services.GetRequiredService<StudioSessions>().Resolve(context, bootstrap: true);
        tab.Browser.Owner = _owner;
        tab.Active = connection;
        Assert.True(session.GetProperty("auditEnabled").GetBoolean());
        browser.DefaultRequestHeaders.Add("X-CSRF", session.GetProperty("csrf").GetString());
        browser.DefaultRequestHeaders.Add("X-Studio-Scope", connection.Handle);
        using var noBearer = await browser.PostAsJsonAsync("/api/v1/managed/audit/policy", new { });
        Assert.Equal(HttpStatusCode.Unauthorized, noBearer.StatusCode);
        browser.DefaultRequestHeaders.Add("Origin", "https://other.invalid");
        using var noCsrf = await browser.PostAsJsonAsync("/api/v1/audit/admin", new { });
        Assert.Equal(HttpStatusCode.Forbidden, noCsrf.StatusCode);
        browser.DefaultRequestHeaders.Remove("Origin");
        async Task<AuditAdminState> Admin(AuditCommand command)
        {
            using var response = await browser.PostAsJsonAsync("/api/v1/audit/admin", new {target.TenantId, target.OrganizationId, command});
            response.EnsureSuccessStatusCode();
            var state = await response.Content.ReadFromJsonAsync<AuditAdminState>();
            Assert.True(state!.Administrator);
            return state;
        }
        var enrolled = await Admin(new("enrol", 0, Guid.NewGuid()));
        var granted = await Admin(new("grant", enrolled.Revision, Guid.NewGuid(), Member: new(_service.Guest.ObjectId, ["read"])));
        browser.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic");
        var request = new ManagedRequest(target.TenantId, target.OrganizationId, Guid.NewGuid(), 0, Protocol: 1);
        using var policy = await browser.PostAsJsonAsync("/api/v1/managed/audit/policy", request);
        policy.EnsureSuccessStatusCode();
        var result = await policy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(granted.Revision, result.GetProperty("revision").GetInt32());
        Assert.Equal(connection.Verified.UserId, result.GetProperty("userId").GetGuid());
        using var unsupported = await browser.PostAsJsonAsync("/api/v1/managed/audit/policy",
            new {target.TenantId, target.OrganizationId, credential = "unsupported"});
        Assert.Equal(HttpStatusCode.BadRequest, unsupported.StatusCode);
    }

    private sealed class SyntheticAuditIdentity(Identity human, TimeProvider clock) : IAuditIdentity
    {
        public Task<AuditOperator> AuthenticateAsync(string token, Guid tenant, CancellationToken ct)
        {
            Assert.Equal("synthetic", token);
            Assert.Equal(human.TenantId, tenant);
            return Task.FromResult(new AuditOperator(human, clock.GetUtcNow().AddMinutes(5)));
        }

        public Task<string> DelegateAsync(DataverseEnvironment target, string token, CancellationToken ct)
        {
            Assert.Equal(human.TenantId, target.TenantId);
            return Task.FromResult("organization-only");
        }
    }
}
