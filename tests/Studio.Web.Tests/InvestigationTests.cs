using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

/// <summary>Real session, card, Dataverse and correlation code with synthetic delegated credentials and HTTP responses.</summary>
public sealed partial class InvestigationTests : IDisposable
{
    private static readonly CancellationToken Ct = CancellationToken.None;
    private const string Resource = "https://sales.crm4.dynamics.com";
    private const string Api = "https://sales.api.crm4.dynamics.com";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("studio-investigation-");
    private readonly Clock _clock = new();
    private readonly Responses _service = new();
    private readonly HttpClient _http;
    private readonly EnvironmentCards _cards;
    private readonly IConfiguration _config;
    private StudioSessions _sessions;
    private readonly Identity _owner = new(Guid.NewGuid(), Guid.NewGuid(), "Studio owner");
    private readonly X509Certificate2 _ownerCert = Certificate("owner");
    private readonly X509Certificate2 _connectorCert = Certificate("connector");
    private string Grant => $"Studio:TenantAccess:{_service.Guest.TenantId:D}";

    public InvestigationTests()
    {
        _config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Studio:CardDirectory"] = _directory.FullName
        }).Build();
        _cards = new EnvironmentCards(new EphemeralDataProtectionProvider(), _config);
        _http = new HttpClient(_service);
        var settings = new StudioSettings("https://studio.invalid",
            new Registration(Guid.NewGuid(), _ownerCert, "/owner"),
            new Registration(Guid.NewGuid(), _connectorCert, "/connector"));
        _sessions = new StudioSessions(_clock, _cards, new DataverseClient(_http), _config, settings);
    }

    public void Dispose()
    {
        _sessions.Dispose();
        _store?.Dispose();
        _http.Dispose();
        _ownerCert.Dispose();
        _connectorCert.Dispose();
        foreach (var file in _directory.EnumerateFiles()) file.Delete();
        _directory.Delete(recursive: true);
    }

    [Fact]
    public async Task Guest_verifies_and_confirms_before_querying_then_opens_related_operations_and_masked_detail()
    {
        _config[Grant] = "Detail";
        _config[$"Studio:Capture:{_service.Guest.TenantId:D}"] = "true";
        var tab = Tab();
        var proposal = await Propose(tab);
        Assert.Equal("all", proposal.Capture);
        Assert.Equal(_service.Guest.TenantId, proposal.TenantId);
        Assert.NotEqual(tab.Owner.TenantId, proposal.TenantId);
        Assert.Null(tab.Active);
        Assert.Empty(_cards.Read(_owner));

        await _sessions.ActivateAsync(tab, proposal.Id, Ct);
        var active = Assert.IsType<ActiveScope>(tab.Active);
        Assert.Equal(_service.Guest, Assert.Single(_cards.Read(_owner)).Account);
        Assert.Equal(2, _service.WhoAmI);
        Assert.Equal(2, _service.Probes);
        await Reject("stale_scope", () => _sessions.ActivateAsync(tab, proposal.Id, Ct));

        var search = await _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request, Classify: true), Ct);
        var matched = Assert.Single(search.Rows);
        Assert.Equal(_service.Anchor, matched.Id);
        Assert.True(matched.HasException);
        Assert.Null(active.Snapshot);
        var view = await Open(tab, active, classify: true);
        Assert.Equal(2, view.GetProperty("rows").GetArrayLength());
        Assert.Equal(2, view.GetProperty("operations").GetArrayLength());
        Assert.DoesNotContain("sensitive", view.GetRawText());
        var snapshot = view.GetProperty("snapshotId").GetString()!;
        var detail = await _sessions.DetailAsync(tab, active.Handle, new(snapshot, _service.Child, "messageblock"), Ct);
        Assert.Equal("available", detail.State);
        Assert.Equal("HTTP 422\n[redacted]", detail.Text);
        Assert.Equal(5, _service.WhoAmI);
        Assert.Equal(2, _service.Classifications);
        Assert.Equal(1, _service.Details);
    }

    [Fact]
    public async Task Default_policy_is_metadata_only_and_dynamic_grants_are_checked_before_every_read()
    {
        var tab = Tab();
        var active = await Connect(tab);
        Assert.Equal("unknown", active.Verified.Capture);
        Assert.Equal(0, _service.CaptureReads);
        var page = await _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request), Ct);
        Assert.Null(Assert.Single(page.Rows).HasException);
        var view = await Open(tab, active);
        var snapshot = view.GetProperty("snapshotId").GetString()!;
        var before = _service.Calls;
        await Reject("policy", () => _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request, Classify: true), Ct));
        await Reject("policy", () => Open(tab, active, classify: true));
        Assert.Equal(before, _service.Calls);

        _config[Grant] = "Classify";
        var classified = await _sessions.SearchAsync(tab, active.Handle, new(RequestId: _service.Request, Classify: true), Ct);
        Assert.True(Assert.Single(classified.Rows).HasException);
        var current = _service.Calls;
        await Reject("policy", () => _sessions.DetailAsync(tab, active.Handle, new(snapshot, _service.Anchor, "exceptiondetails"), Ct));
        Assert.Equal(current, _service.Calls);
        Assert.Equal(0, _service.Details);
    }

    [Fact]
    public async Task Exact_environment_grant_enables_both_masked_fields_until_revoked_without_a_tenant_grant()
    {
        var tab = Tab();
        var active = await Connect(tab);
        var target = active.Verified.Environment;
        var key = $"Studio:EnvironmentAccess:{target.TenantId:D}:{target.OrganizationId:D}";
        Assert.Null(_config[Grant]);
        Assert.Equal(new Capabilities(false, false), DescribeAccess(tab));

        _config[key] = "Detail";
        Assert.Equal(new Capabilities(true, true), DescribeAccess(tab));
        var view = await Open(tab, active, classify: true);
        Assert.DoesNotContain("sensitive", view.GetRawText());
        var message = new DetailRequest(active.Snapshot!.Id, _service.Anchor, "messageblock");
        var exception = message with { Field = "exceptiondetails" };
        Assert.Equal(new TraceDetail("available", "HTTP 422\n[redacted]"),
            await _sessions.DetailAsync(tab, active.Handle, message, Ct));
        Assert.Equal(new TraceDetail("available", "Invalid address\n[redacted]"),
            await _sessions.DetailAsync(tab, active.Handle, exception, Ct));
        Assert.Equal(2, _service.Details);

        _config[key] = null;
        Assert.Equal(new Capabilities(false, false), DescribeAccess(tab));
        var calls = _service.Calls;
        await Reject("policy", () => _sessions.DetailAsync(tab, active.Handle, message, Ct));
        await Reject("policy", () => _sessions.DetailAsync(tab, active.Handle, exception, Ct));
        await Reject("policy", () => Open(tab, active, classify: true));
        Assert.Equal(calls, _service.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_grant_for_another_tenant_or_organization_never_authorizes_the_verified_target(bool otherTenant)
    {
        var tab = Tab();
        var active = await Connect(tab);
        var target = active.Verified.Environment;
        var tenant = otherTenant ? tab.Owner.TenantId : target.TenantId;
        var org = otherTenant ? target.OrganizationId : Guid.NewGuid();
        _config[$"Studio:EnvironmentAccess:{tenant:D}:{org:D}"] = "Detail";
        Assert.Equal(new Capabilities(false, false), DescribeAccess(tab));
        await Open(tab, active);
        var calls = _service.Calls;
        await Reject("policy", () => Open(tab, active, classify: true));
        await Reject("policy", () => _sessions.DetailAsync(tab, active.Handle,
            new(active.Snapshot!.Id, _service.Anchor, "exceptiondetails"), Ct));
        Assert.Equal(calls, _service.Calls);
    }

    [Theory]
    [InlineData("Classify", "Detail", true)]
    [InlineData("Detail", "Classify", true)]
    [InlineData("Metadata", "Detail", false)]
    [InlineData("Detail", "Metadata", false)]
    public async Task Environment_access_cannot_exceed_the_explicit_tenant_ceiling(
        string tenantPolicy, string environmentPolicy, bool canClassify)
    {
        var tab = Tab();
        var active = await Connect(tab);
        var target = active.Verified.Environment;
        _config[Grant] = tenantPolicy;
        _config[$"Studio:EnvironmentAccess:{target.TenantId:D}:{target.OrganizationId:D}"] = environmentPolicy;
        Assert.Equal(new Capabilities(canClassify, false), DescribeAccess(tab));
        await Open(tab, active, classify: canClassify);
        Assert.Equal(canClassify ? 1 : 0, _service.Classifications);
        var calls = _service.Calls;
        if (!canClassify) await Reject("policy", () => Open(tab, active, classify: true));
        await Reject("policy", () => _sessions.DetailAsync(tab, active.Handle,
            new(active.Snapshot!.Id, _service.Anchor, "messageblock"), Ct));
        Assert.Equal(calls, _service.Calls);
    }

    [Fact]
    public async Task Revoking_an_environment_grant_while_reading_prevents_returning_detail()
    {
        var tab = Tab();
        var active = await Connect(tab);
        var target = active.Verified.Environment;
        var key = $"Studio:EnvironmentAccess:{target.TenantId:D}:{target.OrganizationId:D}";
        _config[key] = "Detail";
        await Open(tab, active);
        _service.OnDetail = () => _config[key] = null;
        await Reject("policy", () => _sessions.DetailAsync(tab, active.Handle,
            new(active.Snapshot!.Id, _service.Anchor, "messageblock"), Ct));
        Assert.Equal(1, _service.Details);
    }

    private Capabilities DescribeAccess(Workspace tab) =>
        JsonSerializer.SerializeToElement(_sessions.Describe(tab), JsonSerializerOptions.Web)
            .GetProperty("active").GetProperty("capabilities").Deserialize<Capabilities>(JsonSerializerOptions.Web)!;

    [Fact]
    public async Task Scope_and_snapshot_are_bound_to_one_tab_one_open_and_its_authorized_rows()
    {
        _config[Grant] = "Detail";
        var first = Tab();
        var second = Tab(first.Browser.Id);
        var one = await Connect(first);
        var two = await Connect(second);
        Assert.Equal(one.CardId, two.CardId);
        Assert.NotEqual(one.Handle, two.Handle);
        await Open(first, one);
        await Open(second, two);
        var request = new DetailRequest(one.Snapshot!.Id, _service.Anchor, "messageblock");
        var before = _service.Calls;
        await Reject("stale_scope", () => _sessions.DetailAsync(second, one.Handle, request, Ct));
        await Reject("stale_scope", () => _sessions.DetailAsync(second, two.Handle, request, Ct));
        await Reject("stale_scope", () => _sessions.DetailAsync(first, one.Handle, request with { TraceId = Guid.NewGuid() }, Ct));
        await Reject("invalid_request", () => _sessions.DetailAsync(first, one.Handle, request with { Field = "configuration" }, Ct));
        Assert.Equal(before, _service.Calls);

        await Open(first, one);
        await Reject("stale_scope", () => _sessions.DetailAsync(first, one.Handle, request, Ct));
        var current = request with { SnapshotId = one.Snapshot!.Id };
        _clock.Advance(TimeSpan.FromMinutes(10));
        await Reject("stale_scope", () => _sessions.DetailAsync(first, one.Handle, current, Ct));
        Assert.Null(one.Snapshot);
        Assert.Equal(0, _service.Details);
    }

    [Fact]
    public async Task Reconnect_rejects_substituted_principal_and_foreign_tenant_before_discovery()
    {
        var tab = Tab();
        var active = await Connect(tab);
        var before = _service.Calls;
        var reconnect = new BeginRequest(Id: active.CardId, Intent: "reconnect");
        var differentUser = new GuestCredentials(_service.Guest with { ObjectId = Guid.NewGuid() });
        var differentTenant = new GuestCredentials(_service.Guest with { TenantId = Guid.NewGuid() });
        await Reject("account_mismatch", () => _sessions.DiscoverAsync(Redeem(tab, reconnect), differentUser, Ct));
        await Reject("stale_scope", () => _sessions.DiscoverAsync(Redeem(tab, reconnect), differentTenant, Ct));
        Assert.Equal(before, _service.Calls);
        Assert.Same(active, tab.Active);
        Assert.False(active.Revoked.IsCancellationRequested);
    }

    [Fact]
    public async Task Changed_identity_or_expired_review_cannot_commit_and_replace_the_current_workspace()
    {
        var tab = Tab();
        var active = await Connect(tab);
        var saved = Assert.Single(_cards.Read(_owner));
        var first = await Propose(tab);
        _clock.Advance(TimeSpan.FromMinutes(2));
        await Reject("stale_scope", () => _sessions.ActivateAsync(tab, first.Id, Ct));
        var second = await Propose(tab);
        _service.User = Guid.NewGuid();
        await Reject("stale_scope", () => _sessions.ActivateAsync(tab, second.Id, Ct));
        Assert.Same(active, tab.Active);
        Assert.Equal(saved, Assert.Single(_cards.Read(_owner)));
    }

    [Theory]
    [InlineData(false, "forbidden")]
    [InlineData(true, "user_mismatch")]
    public async Task Lost_access_revokes_scope_and_prevents_later_detail(bool identityChanged, string expected)
    {
        _config[Grant] = "Detail";
        var tab = Tab();
        var active = await Connect(tab);
        await Open(tab, active);
        var request = new DetailRequest(active.Snapshot!.Id, _service.Anchor, "messageblock");
        if (identityChanged) _service.User = Guid.NewGuid();
        else _service.Forbidden = true;
        await Reject(expected, () => _sessions.DetailAsync(tab, active.Handle, request, Ct));
        Assert.Null(tab.Active);
        Assert.True(active.Revoked.IsCancellationRequested);
        var before = _service.Calls;
        await Reject("stale_scope", () => _sessions.DetailAsync(tab, active.Handle, request, Ct));
        Assert.Equal(before, _service.Calls);
        Assert.Equal(0, _service.Details);
    }

    [Fact]
    public async Task Disconnect_cancels_in_flight_content_without_forgetting_the_saved_environment()
    {
        _config[Grant] = "Detail";
        var tab = Tab();
        var active = await Connect(tab);
        await Open(tab, active);
        _service.Pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = _sessions.DetailAsync(tab, active.Handle, new(active.Snapshot!.Id, _service.Anchor, "messageblock"), Ct);
        await _service.Pending.Task.WaitAsync(TimeSpan.FromSeconds(5));
        _sessions.Cancel(tab, disconnect: true);
        await Reject("stale_scope", () => task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(tab.Active);
        Assert.True(active.Revoked.IsCancellationRequested);
        Assert.Equal(active.CardId, Assert.Single(_cards.Read(_owner)).Id);
    }

    private Workspace Tab(string? cookie = null)
    {
        var tab = _sessions.Resolve(Context(cookie), bootstrap: true);
        tab.Browser.Owner = _owner;
        return tab;
    }

    private SignInFlow Redeem(Workspace tab, BeginRequest request)
    {
        var flow = _sessions.Begin(tab, request);
        var context = Context(tab.Browser.Id);
        _sessions.Consume(context, flow.Ticket);
        return _sessions.Consume(context, flow.Ticket, "Connector");
    }

    private async Task<Card> Propose(Workspace tab)
    {
        var flow = Redeem(tab, new(_service.Guest.TenantId));
        await _sessions.DiscoverAsync(flow, new GuestCredentials(_service.Guest), Ct);
        var choice = Assert.Single(flow.Choices);
        return await _sessions.VerifyAsync(tab, choice.Key, Ct);
    }

    private async Task<ActiveScope> Connect(Workspace tab)
    {
        var confirmed = await Propose(tab);
        await _sessions.ActivateAsync(tab, confirmed.Id, Ct);
        return Assert.IsType<ActiveScope>(tab.Active);
    }

    private async Task<JsonElement> Open(Workspace tab, ActiveScope scope, bool classify = false)
    {
        var result = await _sessions.OpenAsync(tab, scope.Handle, new(_service.Correlation, _service.Anchor, classify), Ct);
        return JsonSerializer.SerializeToElement(result, JsonSerializerOptions.Web);
    }

    private static async Task Reject(string code, Func<Task> action)
    {
        var error = await Assert.ThrowsAsync<StudioError>(action);
        Assert.Equal(code, error.Code);
    }

    private static DefaultHttpContext Context(string? cookie)
    {
        var context = new DefaultHttpContext();
        context.Request.Scheme = "https";
        context.Request.Headers["X-Studio-Tab"] = Guid.NewGuid().ToString("D");
        if (cookie != null) context.Request.Headers.Cookie = $"{StudioSessions.Cookie}={cookie}";
        return context;
    }

    private static X509Certificate2 Certificate(string role)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest($"CN={role}.studio.invalid", key, HashAlgorithmName.SHA256);
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 5, 12, 9, 42, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }

    private sealed class GuestCredentials(Identity account) : IDelegation
    {
        public Identity Account => account;
        public Task<string> AccessAsync(Uri origin, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if (origin == StudioAuth.Discovery) return Task.FromResult("discovery-only");
            Assert.Equal(new Uri(Resource), origin);
            return Task.FromResult("organization-only");
        }
    }

    private sealed class Responses : HttpMessageHandler
    {
        public readonly Identity Guest = new(Guid.NewGuid(), Guid.NewGuid(), "Guest");
        public readonly Guid EnvironmentId = Guid.NewGuid(), ApplicationUser = Guid.NewGuid();
        public bool Administrator { get; set; }
        public int Discoveries, Proofs;
        private readonly Guid _organization = Guid.NewGuid(), _childRequest = Guid.NewGuid();
        public readonly Guid Request = Guid.NewGuid(), Correlation = Guid.NewGuid(), Anchor = Guid.NewGuid(), Child = Guid.NewGuid();
        public Guid User = Guid.NewGuid();
        public int Calls, WhoAmI, Probes, CaptureReads, Classifications, Details;
        public bool Forbidden;
        public bool AllowAuditChannel;
        public Action? OnAuditPage;
        public TaskCompletionSource? Pending;
        public Action? OnDetail;

        private object Row(Guid id) => new
        {
            plugintracelogid = id,
            organizationid = _organization,
            correlationid = Correlation,
            requestid = id == Anchor ? Request : _childRequest,
            depth = id == Anchor ? 1 : 2,
            messagename = id == Anchor ? "Update" : "Create",
            primaryentity = id == Anchor ? "account" : "contact",
            typename = id == Anchor ? "Sales.Validate" : "Sales.Audit",
            mode = 0,
            operationtype = 1
        };

        private object Classified(Guid id) => new
        {
            plugintracelogid = id,
            organizationid = _organization,
            correlationid = Correlation,
            exceptiondetails = id == Anchor ? "sensitive upstream failure" : ""
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get, request.Method);
            var uri = request.RequestUri!;
            if (uri.Host == StudioAuth.Discovery.Host)
            {
                Discoveries++;
                Assert.Equal("Bearer discovery-only", request.Headers.Authorization?.ToString());
                Assert.Equal("/api/discovery/v2.0/Instances", uri.AbsolutePath);
                return Json(new
                {
                    value = new[] { new {
                    TenantId = Guest.TenantId, Id = _organization, EnvironmentId, State = 0,
                    Url = Resource, ApiUrl = Api, FriendlyName = "Sales"
                } }
                });
            }

            Assert.Equal(Api, uri.GetLeftPart(UriPartial.Authority));
            bool app = request.Headers.Authorization?.Parameter == "application-only";
            if (!app) Assert.Equal("Bearer organization-only", request.Headers.Authorization?.ToString());
            var path = uri.AbsolutePath;
            var query = Uri.UnescapeDataString(uri.Query);
            if (path.Contains("RetrieveCurrentOrganization"))
            {
                Assert.True(app || AllowAuditChannel);
                return Json(new { Detail = new {
                    OrganizationId = _organization, TenantId = Guest.TenantId, EnvironmentId, State = "Enabled",
                    UrlName = "sales", FriendlyName = "Sales", Endpoints = new {
                        Keys = new[] { "WebApplication", "OrganizationService" },
                        Values = new[] { Resource, Api + "/XRMServices/2011/Organization.svc" }
                    }
                } });
            }
            if (path.EndsWith("/systemusers"))
            {
                Assert.False(app);
                Proofs++;
                return Json(new { value = Administrator ? new[] { new { systemuserid = User } } : [] });
            }
            if (path.EndsWith("/WhoAmI"))
            {
                WhoAmI++;
                return Json(new { OrganizationId = _organization, UserId = app ? ApplicationUser : User });
            }
            if (path.EndsWith($"/organizations({_organization})"))
            {
                CaptureReads++;
                return Json(new { plugintracelogsetting = 2 });
            }
            if (Forbidden) return new HttpResponseMessage(HttpStatusCode.Forbidden);
            if (path.EndsWith("/audits") && AllowAuditChannel)
            {
                OnAuditPage?.Invoke();
                return Json(new {value = new[] {new {auditid = Anchor, createdon = "1970-01-01T00:30:00Z",
                    objecttypecode = "account", operation = 2, action = 2, organizationid = _organization}}});
            }
            if (path.EndsWith("/plugintracelogs"))
            {
                if (query.Contains("$top=1"))
                {
                    Probes++;
                    return Json(new { value = Array.Empty<object>() });
                }
                if (query.Contains("exceptiondetails"))
                {
                    Classifications++;
                    var ids = new[] { Anchor, Child }.Where(id => query.Contains(id.ToString()));
                    return Json(new { value = ids.Select(Classified).ToArray() });
                }
                if (query.Contains($"requestid eq {Request}")) return Json(new { value = new[] { Row(Anchor) } });
                if (query.Contains($"correlationid eq {Correlation}")) return Json(new { value = new[] { Row(Anchor), Row(Child) } });
            }
            foreach (var id in new[] { Anchor, Child })
            {
                if (!path.EndsWith($"/plugintracelogs({id})")) continue;
                if (!query.Contains("messageblock") && !query.Contains("exceptiondetails")) return Json(Row(id));
                Details++;
                OnDetail?.Invoke();
                if (query.Contains("exceptiondetails"))
                {
                    Assert.DoesNotContain("messageblock", query);
                    return Json(new
                    {
                        plugintracelogid = id,
                        organizationid = _organization,
                        correlationid = Correlation,
                        exceptiondetails = "Invalid address\nsensitive@customer.invalid"
                    });
                }
                if (Pending != null)
                {
                    Pending.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                return Json(new
                {
                    plugintracelogid = id,
                    organizationid = _organization,
                    correlationid = Correlation,
                    messageblock = "HTTP 422\nsensitive@customer.invalid"
                });
            }
            throw new InvalidOperationException("Unexpected Dataverse request");
        }

        private static HttpResponseMessage Json(object value) =>
            new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: JsonSerializerOptions.Default) };
    }
}
