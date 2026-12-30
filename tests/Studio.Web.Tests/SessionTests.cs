using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Net.Http.Headers;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

/// <summary>Session state transitions only. No middleware, test identity provider or network.</summary>
public sealed class SessionTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 5, 12, 9, 42, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
            throw new InvalidOperationException("Session state tests must stay offline.");
    }

    private sealed class LocalAccount(Identity account) : IDelegation
    {
        public Identity Account => account;
        public Task<string> AccessAsync(Uri origin, CancellationToken cancellation) =>
            throw new InvalidOperationException("No credential should be requested.");
    }

    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("studio-session-");
    private readonly HttpClient _http = new(new OfflineHandler());
    private readonly X509Certificate2 _ownerCertificate = TestCertificate("owner");
    private readonly X509Certificate2 _connectorCertificate = TestCertificate("connector");
    private readonly Clock _clock = new();
    private readonly EnvironmentCards _cards;
    private readonly StudioSessions _sessions;
    private readonly Identity _owner = new(Guid.NewGuid(), Guid.NewGuid(), "Owner");
    private readonly Identity _account = new(Guid.NewGuid(), Guid.NewGuid(), "Guest-local-identity");
    private readonly VerifiedEnvironment _verified;

    public SessionTests()
    {
        _verified = new VerifiedEnvironment(new DataverseEnvironment(_account.TenantId, Guid.NewGuid(),
            "org-007", "Private tenant label", new Uri("https://private.crm.dynamics.com"),
            new Uri("https://private.api.crm.dynamics.com")), Guid.NewGuid(), "All");
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Studio:CardDirectory"] = _directory.FullName
        }).Build();
        _cards = new EnvironmentCards(new EphemeralDataProtectionProvider(), config);
        var settings = new StudioSettings(BoundaryServer.Origin,
            new Registration(Guid.NewGuid(), _ownerCertificate, "/owner"),
            new Registration(Guid.NewGuid(), _connectorCertificate, "/connector"));
        _sessions = new StudioSessions(_clock, _cards, new DataverseClient(_http), config, settings);
    }

    [Fact]
    public void Legacy_card_loads_as_Microsoft_with_no_reusable_application_credential()
    {
        var keys = new EphemeralDataProtectionProvider();
        var protector = keys.CreateProtector("DataverseStudio.Cards.v1", _owner.Key);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Studio:CardDirectory"] = _directory.FullName }).Build();
        var old = new { Id = Guid.NewGuid(), Target = _verified.Environment, Account = _account,
            _verified.UserId, Revision = Guid.NewGuid() };
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(_owner.Key))) + ".cards";
        File.WriteAllBytes(Path.Combine(_directory.FullName, name),
            protector.Protect(JsonSerializer.SerializeToUtf8Bytes(new[] { old })));
        var cards = new EnvironmentCards(keys, config);
        var migrated = Assert.Single(cards.Read(_owner));
        Assert.Equal(old.Id, migrated.Id);
        Assert.Equal("microsoft", migrated.Method);
        Assert.Null(migrated.CredentialId);
        Assert.Empty(cards.Read(_owner with { ObjectId = Guid.NewGuid() }));
    }

    public void Dispose()
    {
        _sessions.Dispose();
        _http.Dispose();
        _ownerCertificate.Dispose();
        _connectorCertificate.Dispose();
        foreach (var file in _directory.EnumerateFiles()) file.Delete();
        _directory.Delete();
    }

    private static X509Certificate2 TestCertificate(string role)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={role}.studio.invalid", key, HashAlgorithmName.SHA256);
        var now = DateTimeOffset.UtcNow;
        return request.CreateSelfSigned(now.AddMinutes(-1), now.AddHours(1));
    }

    private static DefaultHttpContext Request(Guid tab, string? cookie = null)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Headers["X-Studio-Tab"] = tab.ToString("D");
        if (cookie != null) context.Request.Headers.Cookie = $"{StudioSessions.Cookie}={cookie}";
        return context;
    }

    private static string Cookie(HttpContext context)
    {
        var header = SetCookieHeaderValue.Parse(context.Response.Headers.SetCookie.ToString());
        Assert.Equal(StudioSessions.Cookie, header.Name.Value);
        Assert.True(header.Secure && header.HttpOnly);
        return header.Value.Value!;
    }

    private Workspace SignIn(Identity owner, Guid? tabId = null)
    {
        var id = tabId ?? Guid.NewGuid();
        var anonymous = _sessions.Resolve(Request(id), bootstrap: true);
        var ticket = _sessions.Begin(anonymous, null).Ticket;
        var callback = Request(id, anonymous.Browser.Id);
        _sessions.Consume(callback, ticket);
        var redeemed = _sessions.Consume(callback, ticket, "Owner");
        _sessions.SignedIn(callback, redeemed, owner);
        var workspace = _sessions.Resolve(Request(id, Cookie(callback)), bootstrap: true);
        Assert.Equal(owner, workspace.Owner);
        return workspace;
    }

    private Workspace OpenTab(Workspace first) =>
        _sessions.Resolve(Request(Guid.NewGuid(), first.Browser.Id), bootstrap: true);

    private ActiveScope Attach(Workspace tab, Guid? id = null) =>
        tab.Active = new ActiveScope(id ?? Guid.NewGuid(), new LocalAccount(_account), _verified);

    private static void Reject(int status, Action action) =>
        Assert.Equal(status, Assert.Throws<StudioError>(action).Status);

    [Fact]
    public void Pending_sign_ins_are_bounded_per_peer_and_do_not_displace_signed_in_users()
    {
        var signedIn = SignIn(_owner);
        var active = Attach(signedIn);
        for (var i = 0; i < StudioSessions.AnonymousPerAddress; i++)
        {
            var visitor = _sessions.Resolve(Request(Guid.NewGuid()), bootstrap: true);
            _sessions.Begin(visitor, null);
        }
        var extra = Request(Guid.NewGuid());
        extra.Request.Headers["X-Forwarded-For"] = "192.0.2.30";
        Reject(429, () => _sessions.Resolve(extra, bootstrap: true));
        var otherPeer = Request(Guid.NewGuid());
        otherPeer.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("192.0.2.31");
        Assert.Null(_sessions.Resolve(otherPeer, bootstrap: true).Browser.Owner);
        Assert.Equal(_owner, OpenTab(signedIn).Owner);
        _clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Null(_sessions.Resolve(extra, bootstrap: true).Browser.Owner);
        Assert.False(active.Revoked.IsCancellationRequested);
    }

    [Fact]
    public void Signed_in_session_exposes_a_decreasing_lifetime_without_renewal()
    {
        var signedIn = SignIn(_owner);
        long Remaining() => JsonSerializer.SerializeToElement(_sessions.Describe(signedIn))
            .GetProperty("expiresInMs").GetInt64();
        Assert.Equal(3_600_000L, Remaining());
        _clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(60_000L, Remaining());
        _clock.Advance(TimeSpan.FromMinutes(1));
        Reject(401, () => _sessions.Describe(signedIn));
    }

    [Fact]
    public void Tab_pressure_reclaims_an_idle_tab_without_dropping_a_login_or_active_scope()
    {
        var first = SignIn(_owner);
        var active = Attach(first);
        var pending = OpenTab(first);
        var flow = _sessions.Begin(pending, new BeginRequest(_account.TenantId));
        var abandoned = OpenTab(first);
        _clock.Advance(TimeSpan.FromSeconds(1));
        for (var i = 3; i < 32; i++) OpenTab(first);
        var replacement = OpenTab(first);
        Assert.Equal(32, first.Browser.Tabs.Count);
        Assert.False(first.Browser.Tabs.ContainsKey(abandoned.Id));
        Assert.Same(flow, pending.Flow);
        Assert.False(active.Revoked.IsCancellationRequested);
        Assert.Same(replacement, first.Browser.Tabs[replacement.Id]);
        Reject(401, () => _sessions.Describe(abandoned));
    }

    [Fact]
    public void Owner_and_connector_must_use_distinct_registrations_and_credentials()
    {
        var owner = new Registration(Guid.NewGuid(), _ownerCertificate, "/owner");
        var connector = new Registration(Guid.NewGuid(), _connectorCertificate, "/connector");
        var settings = new StudioSettings(BoundaryServer.Origin, owner, connector);
        Assert.True(settings.Configured);
        Assert.False((settings with { Owner = null }).Configured);
        Assert.False((settings with { Connector = null }).Configured);
        Assert.False((settings with { Connector = connector with { ClientId = owner.ClientId } }).Configured);
        Assert.False((settings with { Connector = connector with { Certificate = owner.Certificate } }).Configured);
    }

    [Fact]
    public void Guest_discovery_cannot_start_before_owner_login()
    {
        var tab = _sessions.Resolve(Request(Guid.NewGuid()), bootstrap: true);
        Reject(401, () => _sessions.Begin(tab, new BeginRequest(_account.TenantId)));
        Assert.Null(tab.Flow);
    }

    [Fact]
    public void Validated_identity_must_use_the_resource_tenant_issuer_and_local_object_id()
    {
        static ClaimsPrincipal Subject(Guid tenant, Guid objectId, Guid? issuer = null) =>
            new(new ClaimsIdentity(
            [
                new Claim("tid", tenant.ToString("D")),
                new Claim("oid", objectId.ToString("D")),
                new Claim("iss", $"https://login.microsoftonline.com/{issuer ?? tenant:D}/v2.0"),
                new Claim("preferred_username", "guest@example.invalid")
            ], "Synthetic"));

        var tenant = _account.TenantId;
        var localId = _account.ObjectId;
        var guest = Subject(tenant, localId);
        Assert.Equal(new Identity(tenant, localId, "guest@example.invalid"), StudioAuth.Validate(guest, tenant));
        Reject(409, () => StudioAuth.Validate(guest, _owner.TenantId));
        Reject(409, () => StudioAuth.Validate(Subject(tenant, localId, _owner.TenantId), tenant));
        Reject(409, () => StudioAuth.Validate(Subject(tenant, Guid.Empty), tenant));
        Reject(409, () => StudioAuth.Validate(Subject(Guid.Empty, localId), null));
        Reject(409, () => StudioAuth.Validate(Subject(StudioAuth.Personal, localId), null));
    }

    [Fact]
    public void Tab_description_exposes_its_own_scope_and_defaults_to_metadata_only()
    {
        var first = SignIn(_owner);
        var another = OpenTab(first);
        var active = Attach(first);
        var firstView = JsonSerializer.SerializeToElement(_sessions.Describe(first), JsonSerializerOptions.Web);
        var otherView = JsonSerializer.SerializeToElement(_sessions.Describe(another), JsonSerializerOptions.Web);
        var target = firstView.GetProperty("active");
        Assert.Equal(_account.Name, target.GetProperty("account").GetString());
        Assert.Equal(active.Handle, target.GetProperty("scope").GetString());
        Assert.False(target.GetProperty("capabilities").GetProperty("classify").GetBoolean());
        Assert.False(target.GetProperty("capabilities").GetProperty("detail").GetBoolean());
        Assert.Equal(JsonValueKind.Null, otherView.GetProperty("active").ValueKind);
        Assert.DoesNotContain(active.Handle, otherView.GetRawText());
        Assert.DoesNotContain(_account.Name, otherView.GetRawText());
    }

    [Fact]
    public void Owner_challenge_is_bound_to_one_browser_and_rotates_session_and_csrf_on_sign_in()
    {
        var tab = Guid.NewGuid();
        var bootstrap = Request(tab);
        var first = _sessions.Resolve(bootstrap, bootstrap: true);
        var other = _sessions.Resolve(Request(tab), bootstrap: true);
        var callback = Request(tab, Cookie(bootstrap));
        var foreign = Request(tab, other.Browser.Id);
        var flow = _sessions.Begin(first, null);
        Assert.Equal("https://login.microsoftonline.com/organizations", flow.Authority);
        Reject(409, () => _sessions.Consume(foreign, flow.Ticket));
        Reject(409, () => _sessions.Consume(callback, flow.Ticket, "Owner"));
        Assert.Same(flow, _sessions.Consume(callback, flow.Ticket));
        Reject(409, () => _sessions.Consume(callback, flow.Ticket));
        Reject(409, () => _sessions.Consume(callback, flow.Ticket, "Connector"));
        Assert.Same(flow, _sessions.Consume(callback, flow.Ticket, "Owner"));
        Reject(409, () => _sessions.Consume(callback, flow.Ticket, "Owner"));
        Reject(409, () => _sessions.SignedIn(foreign, flow, _owner));
        _sessions.SignedIn(callback, flow, _owner);
        var after = _sessions.Resolve(Request(tab, Cookie(callback)), bootstrap: true);
        Assert.Equal(_owner, after.Owner);
        Assert.NotEqual(first.Browser.Id, after.Browser.Id);
        Assert.NotEqual(first.Browser.Csrf, after.Browser.Csrf);
        Reject(401, () => _sessions.Describe(first));
        Reject(401, () => _sessions.Resolve(callback));
        Assert.Null(other.Browser.Owner);
    }

    [Fact]
    public void Tenant_challenge_is_specific_to_the_tab_and_cannot_be_reused_for_owner_login()
    {
        var first = SignIn(_owner);
        var second = OpenTab(first);
        var foreign = SignIn(_owner with { ObjectId = Guid.NewGuid() }, first.Id);
        var target = _account.TenantId;
        var one = _sessions.Begin(first, new BeginRequest(target));
        var two = _sessions.Begin(second, new BeginRequest(Guid.NewGuid()));
        Assert.Same(first.Browser, second.Browser);
        Assert.NotSame(first.Browser, foreign.Browser);
        Assert.Equal($"https://login.microsoftonline.com/{target:D}", one.Authority);
        Assert.NotEqual(one.Authority, two.Authority);
        Assert.NotEqual(one.Ticket, two.Ticket);
        Reject(409, () => _sessions.Consume(Request(first.Id, foreign.Browser.Id), one.Ticket));
        var callback = Request(first.Id, first.Browser.Id);
        Assert.Same(first, _sessions.Consume(callback, one.Ticket).Tab);
        Reject(409, () => _sessions.Consume(callback, one.Ticket, "Owner"));
        Assert.Same(one, _sessions.Consume(callback, one.Ticket, "Connector"));
        Reject(409, () => _sessions.Consume(callback, one.Ticket, "Connector"));
        Reject(409, () => _sessions.SignedIn(callback, one, _account));
        Assert.False(two.Challenged);
        Assert.Same(two, second.Flow);
        Assert.Null(foreign.Flow);
    }

    [Fact]
    public void Invalid_tenant_or_mixed_saved_environment_request_cannot_replace_a_pending_flow()
    {
        var tab = SignIn(_owner);
        var flow = _sessions.Begin(tab, new BeginRequest(_account.TenantId));
        var personal = Guid.Parse("9188040d-6c67-4c5b-b112-36a304b66dad");
        foreach (var invalid in new[]
        {
            new BeginRequest(), new BeginRequest(Guid.Empty), new BeginRequest(personal),
            new BeginRequest(Guid.NewGuid(), Guid.NewGuid(), "open"),
            new BeginRequest(Guid.NewGuid(), Intent: "switch"),
            new BeginRequest(Id: Guid.NewGuid(), Intent: "unknown")
        })
        {
            Reject(400, () => _sessions.Begin(tab, invalid));
            Assert.Same(flow, tab.Flow);
        }
    }

    [Fact]
    public void Replacing_cancelling_or_timing_out_a_challenge_does_not_disconnect_existing_work()
    {
        var tab = SignIn(_owner);
        var active = Attach(tab);
        var context = Request(tab.Id, tab.Browser.Id);
        var first = _sessions.Begin(tab, new BeginRequest(Guid.NewGuid()));
        var replacement = _sessions.Begin(tab, new BeginRequest(Guid.NewGuid()));
        Reject(409, () => _sessions.Consume(context, first.Ticket));
        _sessions.Failed(context, first.Ticket, "Old flow failed");
        Assert.Same(replacement, tab.Flow);
        _sessions.Cancel(tab);
        Reject(409, () => _sessions.Consume(context, replacement.Ticket));
        var expiring = _sessions.Begin(tab, new BeginRequest(Guid.NewGuid()));
        _clock.Advance(TimeSpan.FromMinutes(11));
        Reject(409, () => _sessions.Consume(context, expiring.Ticket));
        Assert.Null(tab.Flow);
        Assert.Same(active, tab.Active);
        Assert.False(active.Revoked.IsCancellationRequested);
        _clock.Advance(TimeSpan.FromHours(1));
        Reject(401, () => _sessions.Resolve(context));
        Assert.True(active.Revoked.IsCancellationRequested);
    }

    [Fact]
    public void Logout_revokes_every_tab_in_the_browser_and_leaves_an_independent_session_intact()
    {
        var first = SignIn(_owner);
        var second = OpenTab(first);
        var independent = SignIn(_owner, first.Id);
        var active = Attach(first);
        var other = Attach(second);
        var separate = Attach(independent);
        var flow = _sessions.Begin(second, new BeginRequest(_account.TenantId));
        var context = Request(first.Id, first.Browser.Id);
        _sessions.Logout(first, context);
        Assert.True(active.Revoked.IsCancellationRequested);
        Assert.True(other.Revoked.IsCancellationRequested);
        Assert.Null(second.Flow);
        Assert.Empty(first.Browser.Tabs);
        Reject(401, () => _sessions.Describe(first));
        Reject(401, () => _sessions.Describe(second));
        Reject(401, () => _sessions.Consume(context, flow.Ticket));
        Assert.Same(separate, independent.Active);
        Assert.False(separate.Revoked.IsCancellationRequested);
        _sessions.Describe(independent);
    }

    [Fact]
    public void Saved_environment_is_protected_at_rest_and_bound_to_both_owner_identifiers()
    {
        var saved = _cards.Save(_owner, _account, _verified, null);
        var original = Assert.Single(_directory.GetFiles("*.cards"));
        var bytes = File.ReadAllBytes(original.FullName);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain(_verified.Environment.Name, text);
        Assert.DoesNotContain(_verified.Environment.ResourceOrigin.Host, text);
        Assert.DoesNotContain(_account.Name, text);
        Assert.DoesNotContain(_owner.ObjectId.ToString(), original.Name);
        Assert.Equal(saved, _cards.Get(_owner with { Name = "Updated label" }, saved.Id));
        Assert.Empty(_cards.Read(_owner with { ObjectId = Guid.NewGuid() }));
        var other = _owner with { TenantId = Guid.NewGuid() };
        Assert.Empty(_cards.Read(other));
        _cards.Save(other, _account, _verified, null);
        var second = _directory.GetFiles("*.cards").Single(file => file.Name != original.Name);
        File.WriteAllBytes(second.FullName, bytes);
        Assert.Throws<CryptographicException>(() => _cards.Read(other));
        Assert.Equal(saved, _cards.Get(_owner, saved.Id));
    }

    [Fact]
    public void Saved_target_pins_identity_until_switch_and_rejects_stale_revisions_or_changed_hosts()
    {
        var tab = SignIn(_owner);
        var saved = _cards.Save(_owner, _account, _verified, null);
        var open = _sessions.Begin(tab, new BeginRequest(Id: saved.Id, Intent: "open"));
        Assert.Equal(saved, open.Pinned);
        Assert.Equal(_account, open.Expected);
        Assert.Equal(_verified.UserId, open.ExpectedUser);
        Assert.Equal(_account.TenantId, open.TenantId);
        var change = _sessions.Begin(tab, new BeginRequest(Id: saved.Id, Intent: "switch"));
        Assert.Equal(saved, change.Pinned);
        Assert.Null(change.Expected);
        Assert.Null(change.ExpectedUser);
        var next = _account with { ObjectId = Guid.NewGuid(), Name = "Another account" };
        var updated = _cards.Save(_owner, next, _verified, saved);
        Assert.Equal(saved.Id, updated.Id);
        Assert.NotEqual(saved.Revision, updated.Revision);
        Reject(409, () => _cards.Save(_owner, _account, _verified, saved));
        var moved = _verified with
        {
            Environment = _verified.Environment with { ApiOrigin = new Uri("https://moved.api.crm.dynamics.com") }
        };
        Reject(409, () => _cards.Save(_owner, next, moved, updated));
        Assert.Equal(updated, Assert.Single(_cards.Read(_owner)));
        var other = SignIn(_owner with { ObjectId = Guid.NewGuid() });
        Reject(404, () => _sessions.Begin(other, new BeginRequest(Id: saved.Id, Intent: "open")));
    }

    [Fact]
    public void Forget_wipes_the_last_owner_card_and_revokes_same_owner_work_across_browsers()
    {
        var first = SignIn(_owner);
        var second = SignIn(_owner, first.Id);
        var unrelated = SignIn(_owner with { TenantId = Guid.NewGuid() });
        var saved = _cards.Save(_owner, _account, _verified, null);
        var active = Attach(first, saved.Id);
        var other = Attach(second, saved.Id);
        var isolated = Attach(unrelated, saved.Id);
        _sessions.Begin(second, new BeginRequest(Id: saved.Id, Intent: "open"));
        _sessions.Begin(unrelated, new BeginRequest(_account.TenantId));
        _sessions.Forget(first, saved.Id);
        Assert.True(active.Revoked.IsCancellationRequested);
        Assert.True(other.Revoked.IsCancellationRequested);
        Assert.Null(second.Flow);
        Assert.Empty(_cards.Read(_owner));
        Assert.Empty(_directory.GetFiles());
        Assert.False(isolated.Revoked.IsCancellationRequested);
        Assert.NotNull(unrelated.Flow);
    }
}
