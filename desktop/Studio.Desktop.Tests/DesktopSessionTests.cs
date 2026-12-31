using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Studio.Dataverse;
using Studio.Identity;
using Xunit;

namespace Studio.Desktop.Tests;

// Exercise the renderer's JSON contract with the real desktop, Dataverse and correlation code.
// Only the Windows identity prompt and the network are replaced.
public sealed class DesktopSessionTests
{
    private static readonly Guid Tenant = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Org = new("20000000-0000-0000-0000-000000000002");
    private static readonly Guid User = new("30000000-0000-0000-0000-000000000003");
    private static readonly Guid Correlation = new("40000000-0000-0000-0000-000000000004");
    private static readonly Guid Parent = new("50000000-0000-0000-0000-000000000005");
    private static readonly Guid Child = new("60000000-0000-0000-0000-000000000006");
    private static readonly DataverseEnvironment Environment = new(Tenant, Org, null, "Unit Test",
        new("https://studio-test.crm4.dynamics.com"), new("https://studio-test.api.crm4.dynamics.com"));
    private const string Marker = "local-test-marker";

    private sealed class Identity(string level) : IDesktopIdentity
    {
        public bool CanSignIn => true;
        public bool CanUseApplication => true;
        public bool Remembered { get; private set; }
        public string EnvironmentName => Environment.Name;
        public string AccessLevel => level;
        public int Prompts { get; private set; }
        public void Dispose() { }
        public void SignOut() { }
        public void Forget() => Remembered = false;

        public Task<LiveAccess> ConnectAsync(nint owner, string method, bool remember, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Prompts++;
            var app = method is not ("microsoft" or "browser");
            if (method == "reconnect") Assert.True(Remembered);
            if (app && remember) Remembered = true;
            return Task.FromResult(new LiveAccess(new(Environment, User, "all"), Marker,
                app ? "Test app" : "Test reader", DateTimeOffset.MaxValue, app));
        }
    }

    private sealed class Transport : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public HttpStatusCode? DenyTraceRead { get; set; }
        public Guid CurrentUser { get; set; } = User;
        public Guid CurrentOrg { get; set; } = Org;
        public TaskCompletionSource? DelayDetail { get; set; }
        public TaskCompletionSource DetailStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private static object Metadata(Guid id, int depth) => new
        {
            plugintracelogid = id, organizationid = Org, correlationid = Correlation, requestid = id, depth,
            typename = depth == 1 ? "ValidateOrder" : "UpdateLine",
            messagename = depth == 1 ? "Create" : "Update", primaryentity = "order", mode = 0,
            performanceexecutionstarttime = DateTimeOffset.UnixEpoch.AddMilliseconds(depth),
            performanceexecutionduration = depth == 1 ? 150 : 40
        };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer " + Marker, request.Headers.Authorization?.ToString());
            var url = request.RequestUri!;
            Assert.Equal(Environment.ApiOrigin.Authority, url.Authority);
            var path = Uri.UnescapeDataString(url.PathAndQuery);
            Requests.Add(path);
            static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
                {Content = JsonContent.Create(value, options: JsonSerializerOptions.Default)};
            if (path == "/api/data/v9.2/WhoAmI")
                return Json(new {OrganizationId = CurrentOrg, UserId = CurrentUser});

            const string traces = "/api/data/v9.2/plugintracelogs";
            Assert.StartsWith(traces, path);
            if (DenyTraceRead is { } status) return new(status);
            if (path.StartsWith(traces + "?", StringComparison.Ordinal))
            {
                Assert.DoesNotContain("messageblock", path);
                if (path.Contains("exceptiondetails"))
                    return Json(new {value = new[] {
                        new {plugintracelogid = Parent, organizationid = Org, correlationid = Correlation, exceptiondetails = ""},
                        new {plugintracelogid = Child, organizationid = Org, correlationid = Correlation, exceptiondetails = "Private classification text"}
                    }});
                Assert.True(path.Contains($"correlationid eq {Correlation}") || path.Contains("createdon ge "));
                return Json(new {value = new[] {Metadata(Parent, 1), Metadata(Child, 2)}});
            }
            Assert.StartsWith($"{traces}({Child})?$select=", path);
            if (!path.EndsWith("messageblock") && !path.EndsWith("exceptiondetails"))
                return Json(Metadata(Child, 2));
            DetailStarted.TrySetResult();
            if (DelayDetail != null) await DelayDetail.Task.WaitAsync(ct);
            var field = path.Split(',')[^1];
            return Json(new Dictionary<string, object>
            {
                ["plugintracelogid"] = Child, ["organizationid"] = Org, ["correlationid"] = Correlation,
                [field] = field == "messageblock" ? "Started for reader@example.invalid" : "Invalid operation\nPassword=private-input"
            });
        }
    }

    private sealed class Fixture : IDisposable
    {
        public Identity Identity { get; }
        public Transport Api { get; } = new();
        public DesktopSession Session { get; }

        public Fixture(string level = "Detail", bool automation = false)
        {
            Identity = new(level);
            Session = new("WPF", Identity, new HttpClient(Api), automation) {Owner = 1};
        }
        public void Dispose() => Session.Dispose();

        public async Task<JsonElement> Call(string action, object? body = null)
        {
            var reply = await Session.RunAsync(action, JsonSerializer.SerializeToElement(body ?? new { }));
            var json = JsonSerializer.SerializeToElement(reply, JsonSerializerOptions.Web);
            Assert.DoesNotContain(Marker, json.GetRawText());
            return json;
        }

        public async Task<Guid> Connect(string method = "microsoft", bool remember = false)
        {
            var state = await Call("connect", new {method, live = true, remember});
            var scope = state.GetProperty("active").GetGuid();
            var workspace = Assert.Single(state.GetProperty("workspaces").EnumerateArray());
            Assert.True(workspace.GetProperty("live").GetBoolean());
            Assert.Equal(scope, workspace.GetProperty("scope").GetGuid());
            Assert.Equal(Org, workspace.GetProperty("organizationId").GetGuid());
            return scope;
        }

        public async Task<Guid> Open(Guid scope) => (await Call("open", new {scope, correlationId = Correlation}))
            .GetProperty("snapshotId").GetGuid();

        public Task<JsonElement> Detail(Guid scope, Guid snapshotId, string field = "messageblock", Guid? row = null) =>
            Call("detail", new {scope, snapshotId, traceId = row ?? Child, field});
    }

    private static void AssertEmpty(JsonElement state)
    {
        Assert.Equal(JsonValueKind.Null, state.GetProperty("active").ValueKind);
        Assert.Empty(state.GetProperty("workspaces").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("pendingLink").ValueKind);
    }

    [Fact]
    public async Task MetadataFirstThenCorrelatedOpenAndMaskedDetails()
    {
        using var f = new Fixture();
        AssertEmpty(await f.Call("session"));
        Assert.Equal(0, f.Identity.Prompts);
        var scope = await f.Connect();
        Assert.Empty(f.Api.Requests);
        var from = DateTimeOffset.UnixEpoch;
        var result = await f.Call("search", new {scope, from, to = from.AddDays(1), classify = false});
        Assert.Equal(2, result.GetProperty("rows").GetArrayLength());
        Assert.DoesNotContain(f.Api.Requests, r => r.Contains("exceptiondetails") || r.Contains("messageblock"));

        var open = await f.Call("open", new {scope, correlationId = Correlation, classify = true});
        Assert.Equal(2, open.GetProperty("metrics").GetProperty("executionCount").GetInt32());
        Assert.Equal(2, open.GetProperty("metrics").GetProperty("requestCount").GetInt32());
        Assert.DoesNotContain("Private classification text", open.GetRawText());
        var row = Assert.Single(open.GetProperty("rows").EnumerateArray(), r => r.GetProperty("id").GetGuid() == Child);
        Assert.True(row.GetProperty("hasException").GetBoolean());
        var snapshot = open.GetProperty("snapshotId").GetGuid();
        var message = await f.Detail(scope, snapshot);
        var exception = await f.Detail(scope, snapshot, "exceptiondetails");
        Assert.Equal("available", message.GetProperty("state").GetString());
        Assert.Equal("Started for [redacted]", message.GetProperty("text").GetString());
        Assert.Equal("available", exception.GetProperty("state").GetString());
        Assert.Equal("Invalid operation\n[redacted]", exception.GetProperty("text").GetString());
        Assert.Equal(4, f.Api.Requests.Count(r => r.EndsWith("/WhoAmI")));
    }

    [Fact]
    public async Task DetailRequiresCurrentSnapshotMemberAndPermittedField()
    {
        using var f = new Fixture();
        var scope = await f.Connect();
        var stale = await f.Open(scope);
        var current = await f.Open(scope);
        Assert.NotEqual(current, stale);
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, stale));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, current, row: User));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, current, "secureconfiguration"));
        Assert.False(f.Api.DetailStarted.Task.IsCompleted);
        await f.Call("signout");
        var before = f.Api.Requests.Count;
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, current));
        Assert.Equal(before, f.Api.Requests.Count);
    }

    [Theory]
    [InlineData("Metadata")]
    [InlineData("Classify")]
    public async Task RendererCannotGrantItselfAdditionalAccess(string level)
    {
        using var f = new Fixture(level);
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        var before = f.Api.Requests.Count;
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot, "exceptiondetails"));
        if (level == "Metadata")
            await Assert.ThrowsAsync<DesktopError>(() => f.Call("open", new {scope, correlationId = Correlation, classify = true}));
        Assert.Equal(before, f.Api.Requests.Count);
    }

    [Theory]
    [InlineData("denied")]
    [InlineData("unauthorized")]
    [InlineData("user")]
    [InlineData("organization")]
    public async Task RevocationClearsLeaseSnapshotAndPendingLink(string cause)
    {
        using var f = new Fixture();
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        var link = (await f.Call("share", new {scope, traceId = Child})).GetString();
        await f.Call("resolve", new {link});
        var changes = 0;
        f.Session.Changed += () => changes++;
        if (cause == "user") f.Api.CurrentUser = Org;
        else if (cause == "organization") f.Api.CurrentOrg = Tenant;
        else f.Api.DenyTraceRead = cause == "denied" ? HttpStatusCode.Forbidden : HttpStatusCode.Unauthorized;
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
        Assert.Equal(1, changes);
        AssertEmpty(await f.Call("session"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Open(scope));
    }

    [Fact]
    public async Task LinkNeedsExplicitReviewAndAFreshReadUnderNewScope()
    {
        using var f = new Fixture();
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("share", new {scope, traceId = User}));
        var link = (await f.Call("share", new {scope, traceId = Child})).GetString()!;
        Assert.StartsWith("dsv-wpf://trace/", link);
        Assert.DoesNotContain(Environment.Name, link);
        var before = f.Api.Requests.Count;
        var wrong = await f.Call("resolve", new {link = link.Replace("/trace/", "/trace/x")});
        Assert.Equal(JsonValueKind.String, wrong.GetProperty("linkError").ValueKind);
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        var review = await f.Call("resolve", new {link});
        Assert.Equal("Test reader", review.GetProperty("pendingLink").GetProperty("account").GetString());
        Assert.Equal(JsonValueKind.Null, review.GetProperty("reopenTraceId").ValueKind);
        await f.Call("cancel");
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        await f.Call("resolve", new {link});
        var confirmed = await f.Call("confirm");
        var next = confirmed.GetProperty("active").GetGuid();
        Assert.NotEqual(scope, next);
        Assert.Equal(Child, confirmed.GetProperty("reopenTraceId").GetGuid());
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
        Assert.Equal(before, f.Api.Requests.Count);
        var reopened = await f.Call("open", new {scope = next, traceId = Child});
        Assert.NotEqual(snapshot, reopened.GetProperty("snapshotId").GetGuid());
        Assert.Equal(2, reopened.GetProperty("rows").GetArrayLength());
    }

    [Fact]
    public async Task SignOutCancelsAnInFlightDetail()
    {
        using var f = new Fixture();
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        f.Api.DelayDetail = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = f.Detail(scope, snapshot);
        await f.Api.DetailStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        AssertEmpty(await f.Call("signout"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task RememberAndReconnectAreExplicitAndForgetClosesApplicationWorkspace()
    {
        using var f = new Fixture();
        var scope = await f.Connect("secret", remember: true);
        var signedOut = await f.Call("signout");
        AssertEmpty(signedOut);
        Assert.True(signedOut.GetProperty("remembered").GetBoolean());
        Assert.Equal(1, f.Identity.Prompts);
        var reconnected = await f.Connect("reconnect");
        Assert.NotEqual(scope, reconnected);
        Assert.Equal(2, f.Identity.Prompts);
        var forgotten = await f.Call("forget", new {live = true});
        AssertEmpty(forgotten);
        Assert.False(forgotten.GetProperty("remembered").GetBoolean());
        await Assert.ThrowsAsync<DesktopError>(() => f.Open(reconnected));
    }

    [Fact]
    public async Task SmokeMasksConfigurationAndNeverPromptsEvenWhenIdentityIsAvailable()
    {
        using var f = new Fixture(automation: true);
        var state = await f.Call("session");
        AssertEmpty(state);
        Assert.True(state.GetProperty("automation").GetBoolean());
        Assert.False(state.GetProperty("liveConfigured").GetBoolean());
        Assert.False(state.GetProperty("canSignIn").GetBoolean());
        Assert.False(state.GetProperty("canUseApplication").GetBoolean());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("environmentName").ValueKind);
        await Assert.ThrowsAsync<DesktopError>(() => f.Connect());
        await Assert.ThrowsAsync<DesktopError>(() => f.Connect("secret", remember: true));
        Assert.Equal(0, f.Identity.Prompts);
        Assert.Empty(f.Api.Requests);
    }
}
