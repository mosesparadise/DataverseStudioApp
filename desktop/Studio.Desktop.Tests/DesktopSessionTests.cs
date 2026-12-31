using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Studio.Dataverse;
using Studio.Identity;
using Xunit;

namespace Studio.Desktop.Tests;

// Exercise the renderer's JSON contract with the real desktop, Dataverse and correlation code.
// Only the Windows identity prompt and the network are replaced.
public sealed partial class DesktopSessionTests
{
    private static readonly Guid Tenant = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid Org = new("20000000-0000-0000-0000-000000000002");
    private static readonly Guid User = new("30000000-0000-0000-0000-000000000003");
    private static readonly Guid Correlation = new("40000000-0000-0000-0000-000000000004");
    private static readonly Guid Parent = new("50000000-0000-0000-0000-000000000005");
    private static readonly Guid Child = new("60000000-0000-0000-0000-000000000006");
    private static readonly DataverseEnvironment Environment = new(Tenant, Org, null, "Unit Test",
        new("https://studio-test.crm4.dynamics.com"), new("https://studio-test.api.crm4.dynamics.com"));
    private static readonly DataverseEnvironment Other = new(Guid.NewGuid(), Guid.NewGuid(), null, "Another environment",
        new("https://studio-next.crm.dynamics.com"), new("https://studio-next.api.crm.dynamics.com"));
    // Deliberately use the same display label. Only the host's ID can choose the target.
    private static readonly SavedEnvironmentInfo Personal = new(Guid.NewGuid(), "Development",
        Environment.ResourceOrigin.Host, Guid.NewGuid(), "Detail", false, true, true);
    private static readonly SavedEnvironmentInfo Application = new(Guid.NewGuid(), "Development",
        Other.ResourceOrigin.Host, Guid.NewGuid(), "Metadata", true, true, false);
    private const string Marker = "local-test-marker";

    private sealed class Identity(string level) : IDesktopIdentity
    {
        public DataverseEnvironment? Current { get; set; } = Environment;
        public DataverseEnvironment? Saved { get; set; }
        public (DataverseEnvironment Target, bool Save)? NextChoice { get; set; }
        public bool FailToSave { get; set; }
        public bool ConfigLocked { get; set; }
        public bool TemporaryEnvironment { get; private set; }
        public bool SavedEnvironment => Saved != null || Catalog.Count > 0;
        public string? SavedEnvironmentName => Saved?.Name;
        public bool CanSignIn => Current != null;
        public bool CanUseApplication => Current != null;
        public bool Remembered { get; private set; }
        public string? EnvironmentName => Current?.Name;
        public string AccessLevel => Selected?.AccessLevel ?? level;
        public void MaskDetails()
        {
            if (level == "Unmasked") level = "Detail";
        }
        public List<SavedEnvironmentInfo> Catalog { get; } = [];
        public DataverseEnvironment? SelectOnRefresh { get; set; }
        public IReadOnlyList<SavedEnvironmentInfo> Environments
        {
            get
            {
                if (SelectOnRefresh != null) Saved = Current = SelectOnRefresh;
                return Catalog;
            }
        }
        private SavedEnvironmentInfo? Selected => Catalog.Find(e => e.Host == Current?.ResourceOrigin.Host);
        public Guid? SelectedEnvironmentId => Selected?.Id;
        public (Guid Id, string Method, bool Remember)? LastSavedAttempt { get; private set; }
        public string? LastSetupMethod { get; private set; }
        public Guid SavedCaller { get; set; } = User;
        public TaskCompletionSource? DelayConnect { get; set; }
        public bool FailToConnect { get; set; }
        public bool Timeout { get; set; }
        public bool FailToSignOut { get; set; }
        public int EndedSessions { get; private set; }
        public int Prompts { get; private set; }
        public void Dispose() { }
        public void SignOut()
        {
            if (TemporaryEnvironment) Current = Saved;
            TemporaryEnvironment = false;
            if (FailToSignOut) throw new IOException(Marker);
        }
        public void EndSession()
        {
            EndedSessions++;
            SignOut();
        }

        public void Accept(LiveAccess verified)
        {
            if (NextChoice is not { } choice) return;
            Assert.Equal(choice.Target, verified.Target.Environment);
            NextChoice = null;
            if (FailToSave) throw new IOException("private-storage-marker");
            Current = choice.Target;
            TemporaryEnvironment = !choice.Save;
            if (choice.Save) Saved = Current;
        }

        public void RemoveEnvironment()
        {
            Saved = Current = null;
            TemporaryEnvironment = Remembered = false;
        }
        public void Forget() => Remembered = false;
        public void RemoveEnvironment(Guid id)
        {
            var current = SelectedEnvironmentId == id;
            Assert.Equal(1, Catalog.RemoveAll(e => e.Id == id));
            if (current) RemoveEnvironment();
        }

        public void Forget(Guid id)
        {
            var item = Catalog.FindIndex(e => e.Id == id);
            Catalog[item] = Catalog[item] with { Remembered = false };
        }

        public async Task<LiveAccess> ConnectSavedAsync(nint owner, Guid id, string method, bool remember, CancellationToken ct)
        {
            LastSavedAttempt = (id, method, remember);
            if (Timeout) throw new TimeoutException(Marker);
            if (FailToConnect) throw new InvalidOperationException(Marker);
            if (DelayConnect != null) await DelayConnect.Task.WaitAsync(ct);
            var item = Catalog.Single(e => e.Id == id);
            var target = item.Host == Environment.ResourceOrigin.Host ? Environment : Other;
            NextChoice = (target, true);
            return new(new(target, SavedCaller, "all"), Marker, "Saved reader", DateTimeOffset.MaxValue, item.Application);
        }

        public Task<LiveAccess> SetupAsync(nint owner, string setupMethod, CancellationToken ct)
        {
            Assert.Equal((nint)1, owner);
            LastSetupMethod = setupMethod;
            return ConnectAsync(owner, "connectionString", false, ct);
        }

        public Task<LiveAccess> ConnectAsync(nint owner, string method, bool remember, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Prompts++;
            if (method == "connectionString")
            {
                Assert.False(remember);
                if (NextChoice is not { } choice) throw new OperationCanceledException();
                return Task.FromResult(new LiveAccess(new(choice.Target, User, "all"), Marker,
                    "Test reader", DateTimeOffset.MaxValue, false));
            }
            var app = method is not ("microsoft" or "browser");
            if (method == "reconnect") Assert.True(Remembered);
            if (app && remember) Remembered = true;
            return Task.FromResult(new LiveAccess(new(Current!, User, "all"), Marker,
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

        public Fixture(string level = "Detail", bool automation = false, string candidate = "WPF")
        {
            Identity = new(level);
            Session = new(candidate, Identity, new HttpClient(Api), automation) {Owner = 1};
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

        public Task<JsonElement> Setup(Guid? scope = null) => Call("connect", scope is null
            ? new {method = "connectionString", live = true, remember = false}
            : new {method = "connectionString", live = true, remember = false, scope});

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
    public async Task FirstSetupSavesOnlyTheNativeSelectionAndRemovalWorksWhileSignedOut()
    {
        using var f = new Fixture();
        f.Identity.Current = null;
        var empty = await f.Call("session");
        AssertEmpty(empty);
        Assert.False(empty.GetProperty("liveConfigured").GetBoolean());
        Assert.False(empty.GetProperty("savedEnvironment").GetBoolean());
        Assert.False(empty.GetProperty("configLocked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("environmentName").ValueKind);
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment"));
        f.Identity.NextChoice = (Environment, true);
        var connected = await f.Setup();
        Assert.True(connected.GetProperty("liveConfigured").GetBoolean());
        Assert.True(connected.GetProperty("savedEnvironment").GetBoolean());
        Assert.False(connected.GetProperty("temporaryEnvironment").GetBoolean());
        Assert.False(connected.GetProperty("remembered").GetBoolean());
        Assert.Equal(Environment.Name, connected.GetProperty("savedEnvironmentName").GetString());
        var workspace = Assert.Single(connected.GetProperty("workspaces").EnumerateArray());
        Assert.Equal(Org, workspace.GetProperty("organizationId").GetGuid());
        Assert.Equal("microsoft", workspace.GetProperty("method").GetString());
        Assert.DoesNotContain("connectionString", connected.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("clientSecret", connected.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", connected.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, f.Identity.Prompts);
        Assert.Empty(f.Api.Requests);

        var signedOut = await f.Call("signout");
        AssertEmpty(signedOut);
        Assert.Equal(Environment.Name, signedOut.GetProperty("environmentName").GetString());
        var removed = await f.Call("removeEnvironment");
        AssertEmpty(removed);
        Assert.False(removed.GetProperty("savedEnvironment").GetBoolean());
        Assert.False(removed.GetProperty("liveConfigured").GetBoolean());
        Assert.Equal(JsonValueKind.Null, removed.GetProperty("savedEnvironmentName").ValueKind);
    }

    [Fact]
    public async Task TemporarySwitchRevokesOldSelectionAndSignOutRestoresSavedEnvironment()
    {
        using var f = new Fixture();
        f.Identity.Saved = Environment;
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        f.Identity.NextChoice = (Other, false);
        var switched = await f.Setup(scope);
        var next = switched.GetProperty("active").GetGuid();
        Assert.NotEqual(scope, next);
        Assert.True(switched.GetProperty("temporaryEnvironment").GetBoolean());
        Assert.Equal(Environment.Name, switched.GetProperty("savedEnvironmentName").GetString());
        Assert.Equal(Other.Name, switched.GetProperty("environmentName").GetString());
        var only = Assert.Single(switched.GetProperty("workspaces").EnumerateArray());
        Assert.Equal(Other.TenantId, only.GetProperty("tenantId").GetGuid());
        Assert.Equal(Other.OrganizationId, only.GetProperty("organizationId").GetGuid());
        var count = f.Api.Requests.Count;
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
        await Assert.ThrowsAsync<DesktopError>(() => f.Setup(scope));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment", new {scope}));
        Assert.Equal(count, f.Api.Requests.Count);
        Assert.Equal(2, f.Identity.Prompts);
        var signOut = await f.Call("signout");
        AssertEmpty(signOut);
        Assert.False(signOut.GetProperty("temporaryEnvironment").GetBoolean());
        Assert.Equal(Environment.Name, signOut.GetProperty("environmentName").GetString());
    }

    [Fact]
    public async Task ActiveRemovalRequiresExactScopeAndClearsRememberedCredentialsAndPendingLink()
    {
        using var f = new Fixture();
        f.Identity.Saved = Environment;
        var scope = await f.Connect("secret", remember: true);
        await f.Open(scope);
        var link = (await f.Call("share", new {scope, traceId = Child})).GetString();
        await f.Call("resolve", new {link});
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment", new {scope, target = Other.Name}));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment", new {scope = (Guid?)null}));
        using var duplicate = JsonDocument.Parse($$"""{"scope":"{{Guid.NewGuid()}}","scope":"{{scope}}"}""");
        await Assert.ThrowsAsync<DesktopError>(() => f.Session.RunAsync("removeEnvironment", duplicate.RootElement));
        Assert.True(f.Identity.Remembered);
        Assert.Equal(scope, (await f.Call("session")).GetProperty("active").GetGuid());
        var cleared = await f.Call("removeEnvironment", new {scope});
        AssertEmpty(cleared);
        Assert.False(cleared.GetProperty("remembered").GetBoolean());
        Assert.False(cleared.GetProperty("savedEnvironment").GetBoolean());
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Open(scope));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancelOrStorageFailureKeepsPriorWorkspaceAndSnapshot(bool failToSave)
    {
        using var f = new Fixture();
        f.Identity.Saved = Environment;
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        await Assert.ThrowsAsync<DesktopError>(() => f.Setup());
        Assert.Equal(1, f.Identity.Prompts);
        if (failToSave)
        {
            f.Identity.NextChoice = (Other, true);
            f.Identity.FailToSave = true;
            var error = await Assert.ThrowsAsync<DesktopError>(() => f.Setup(scope));
            Assert.DoesNotContain("private-storage-marker", error.Message);
        }
        else await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Setup(scope));
        var state = await f.Call("session");
        Assert.Equal(scope, state.GetProperty("active").GetGuid());
        Assert.Equal(Environment.Name, state.GetProperty("savedEnvironmentName").GetString());
        Assert.Equal(2, f.Identity.Prompts);
        Assert.Equal("available", (await f.Detail(scope, snapshot)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task LockedConfigurationPreventsSetupAndRemovalButKeepsConfiguredSignIn()
    {
        using var f = new Fixture();
        f.Identity.ConfigLocked = true;
        f.Identity.Saved = Environment;
        Assert.True((await f.Call("session")).GetProperty("configLocked").GetBoolean());
        await Assert.ThrowsAsync<DesktopError>(() => f.Setup());
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment"));
        Assert.Equal(0, f.Identity.Prompts);
        var scope = await f.Connect();
        await Assert.ThrowsAsync<DesktopError>(() => f.Setup(scope));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment", new {scope}));
        Assert.Equal(1, f.Identity.Prompts);
        Assert.Equal(scope, (await f.Call("session")).GetProperty("active").GetGuid());
    }

    [Theory]
    [InlineData("discover")]
    [InlineData("discoverBrowser")]
    [InlineData("microsoft")]
    [InlineData("browser")]
    [InlineData("secret")]
    [InlineData("installed")]
    [InlineData("pfx")]
    public async Task NewEnvironmentPresetReachesTheNativePromptWithNoSavedTarget(string setupMethod)
    {
        using var f = new Fixture();
        f.Identity.Current = null;
        f.Identity.NextChoice = (Environment, true);
        var body = new { method = "connectionString", setupMethod, live = true, remember = false };
        var result = await f.Call("connect", body);
        Assert.Equal(setupMethod, f.Identity.LastSetupMethod);
        Assert.True(result.GetProperty("savedEnvironment").GetBoolean());
        Assert.Equal(Org, result.GetProperty("workspaces")[0].GetProperty("organizationId").GetGuid());
        var scope = result.GetProperty("active").GetGuid();
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect", body));
        Assert.Equal(1, f.Identity.Prompts);
        f.Identity.NextChoice = (Other, false);
        var next = await f.Call("connect", new { body.method, body.setupMethod, body.live, body.remember, scope });
        Assert.Equal(Other.OrganizationId, next.GetProperty("workspaces")[0].GetProperty("organizationId").GetGuid());
        Assert.NotEqual(scope, next.GetProperty("active").GetGuid());
        Assert.Equal(2, f.Identity.Prompts);
        Assert.Null(f.Identity.LastSavedAttempt);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ManagedAndSmokeSessionsCannotOpenPresetSetup(bool automation)
    {
        using var f = new Fixture(automation: automation);
        f.Identity.ConfigLocked = !automation;
        foreach (var setupMethod in new[] { "browser", "discover", "discoverBrowser" })
            await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect",
                new { method = "connectionString", setupMethod, live = true, remember = false }));
        Assert.Equal(0, f.Identity.Prompts);
    }

    [Theory]
    [InlineData("microsoft")]
    [InlineData("discover")]
    [InlineData("discoverBrowser")]
    public async Task SetupPresetCannotTargetAnotherCommandOrSavedConnection(string setupMethod)
    {
        using var f = Catalog();
        foreach (var method in new[] { "microsoft", "secret", "reconnect", "browser", "installed", "pfx" })
            await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect", new { method, setupMethod, live = true, remember = false }));
        foreach (var method in new[] { "saved", "changeAccess", "connectionString", "browser" })
            await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect",
                new { method, setupMethod, live = true, remember = false, environmentId = Personal.Id }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("forget", new { setupMethod, live = true }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment", new { setupMethod }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("session", new { setupMethod }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("signout", new { setupMethod }));
        Assert.Equal(0, f.Identity.Prompts);
        Assert.Null(f.Identity.LastSavedAttempt);
        Assert.Empty(f.Api.Requests);
    }

    [Theory]
    [InlineData("connectionString")]
    [InlineData("url")]
    [InlineData("tenantId")]
    [InlineData("clientSecret")]
    [InlineData("accessLevel")]
    [InlineData("rememberEnvironment")]
    public async Task RendererCannotSupplyNativeSetupValues(string field)
    {
        using var f = new Fixture();
        var body = new Dictionary<string, object>
        {
            ["method"] = "connectionString", ["live"] = true, ["remember"] = false, [field] = "private-input"
        };
        var error = await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect", body));
        Assert.DoesNotContain("private-input", error.Message);
        body["setupMethod"] = "discover";
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect", body));
        Assert.Equal(0, f.Identity.Prompts);
        Assert.Empty(f.Api.Requests);
    }

    [Theory]
    [InlineData("""{"method":"connectionString","live":true}""")]
    [InlineData("""{"method":"connectionString","remember":"false","live":true}""")]
    [InlineData("""{"method":"connectionString","remember":true,"live":true}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":false}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"scope":"bad"}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"scope":null}""")]
    [InlineData("""{"method":"microsoft","method":"connectionString","remember":false,"live":true}""")]
    [InlineData("""{"method":"connectionString","remember":true,"remember":false,"live":true}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"setupMethod":null}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"setupMethod":42}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"setupMethod":"saved"}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"setupMethod":"microsoft","setupMethod":"browser"}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"setupMethod":"pfx","certificatePath":"private"}""")]
    [InlineData("""{"method":"connectionString","remember":true,"live":true,"setupMethod":"secret"}""")]
    [InlineData("""{"method":"connectionString","remember":true,"live":true,"setupMethod":"discover"}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":false,"setupMethod":"discoverBrowser"}""")]
    [InlineData("""{"method":"connectionString","remember":false,"live":true,"setupMethod":"changeAccess"}""")]
    [InlineData("""{"method":"discover","remember":false,"live":true}""")]
    [InlineData("""{"method":"discoverBrowser","remember":false,"live":true}""")]
    public async Task MalformedSetupRequestsNeverReachThePrompt(string request)
    {
        using var f = new Fixture();
        using var body = JsonDocument.Parse(request);
        await Assert.ThrowsAsync<DesktopError>(() => f.Session.RunAsync("connect", body.RootElement));
        Assert.Equal(0, f.Identity.Prompts);
    }

    [Fact]
    public async Task CancelingAPendingConnectionPreservesTheExistingInvestigationAndAllowsRetry()
    {
        using var f = Catalog("Electron");
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        f.Identity.DelayConnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = Switch(f, Application.Id, scope);
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("cancelConnect", new { scope }));
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id, scope));
        Assert.False(pending.IsCompleted);
        await f.Call("cancelConnect");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("available", (await f.Detail(scope, snapshot)).GetProperty("state").GetString());
        f.Identity.DelayConnect = null;
        var next = await Switch(f, Application.Id, scope);
        Assert.NotEqual(scope, next.GetProperty("active").GetGuid());
    }

    [Fact]
    public async Task SignInTimeoutGivesRecoveryAdviceWithoutExposingTheUnderlyingException()
    {
        using var f = Catalog("Electron");
        f.Identity.Timeout = true;
        var error = await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id));
        Assert.Contains("timed out", error.Message);
        Assert.Contains("browser", error.Message);
        Assert.DoesNotContain(Marker, error.Message);
        AssertEmpty(await f.Call("session"));
    }

    [Theory]
    [InlineData("WPF")]
    [InlineData("Avalonia")]
    [InlineData("Electron")]
    public async Task UnmaskedTextIsExplicitAndOnlyAvailableOnTheScopedDetailEndpoint(string candidate)
    {
        using var f = new Fixture("Unmasked", candidate: candidate);
        var scope = await f.Connect();
        var state = await f.Call("session");
        var capabilities = state.GetProperty("workspaces")[0].GetProperty("capabilities");
        Assert.True(capabilities.GetProperty("detail").GetBoolean());
        Assert.True(capabilities.GetProperty("unmasked").GetBoolean());
        var opened = await f.Call("open", new { scope, correlationId = Correlation, classify = true });
        Assert.DoesNotContain("Private classification text", opened.GetRawText());
        Assert.DoesNotContain("reader@example.invalid", opened.GetRawText());
        Assert.DoesNotContain("private-input", opened.GetRawText());
        var snapshot = opened.GetProperty("snapshotId").GetGuid();
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot, "secureconfiguration"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot, row: User));
        var message = await f.Detail(scope, snapshot);
        var exception = await f.Detail(scope, snapshot, "exceptiondetails");
        Assert.True(message.GetProperty("unmasked").GetBoolean());
        Assert.True(exception.GetProperty("unmasked").GetBoolean());
        Assert.Equal("Started for reader@example.invalid", message.GetProperty("text").GetString());
        Assert.Equal("Invalid operation\nPassword=private-input", exception.GetProperty("text").GetString());
        var link = (await f.Call("share", new { scope, traceId = Child })).GetString();
        Assert.DoesNotContain("private-input", link);
        Assert.DoesNotContain("unmasked", link, StringComparison.OrdinalIgnoreCase);
        var review = await f.Call("resolve", new { link });
        var reopened = await f.Call("confirm", new { reviewId = ReviewId(review) });
        Assert.False(reopened.GetProperty("workspaces")[0].GetProperty("capabilities").GetProperty("unmasked").GetBoolean());
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
    }

    [Fact]
    public async Task MaskNowCancelsAnOutstandingOriginalAndRequiresANewSelection()
    {
        using var f = new Fixture("Unmasked");
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        f.Api.DelayDetail = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = f.Detail(scope, snapshot);
        await f.Api.DetailStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("maskDetails", new { scope = Guid.NewGuid() }));
        var result = await f.Call("maskDetails", new { scope });
        var next = result.GetProperty("active").GetGuid();
        Assert.NotEqual(scope, next);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
        f.Api.DelayDetail = null;
        var fresh = await f.Open(next);
        var message = await f.Detail(next, fresh);
        Assert.False(message.GetProperty("unmasked").GetBoolean());
        Assert.Equal("Started for [redacted]", message.GetProperty("text").GetString());
        Assert.Equal(1, f.Identity.Prompts);
    }

    [Fact]
    public async Task ManagedSessionsAndRendererFlagsCannotRequestOriginals()
    {
        using var f = new Fixture("Unmasked");
        f.Identity.ConfigLocked = true;
        var scope = await f.Connect();
        var snapshotId = await f.Open(scope);
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("detail",
            new { scope, snapshotId, traceId = Child, field = "messageblock", unmasked = true }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("unmaskDetails", new { scope }));
        Assert.False(f.Api.DetailStarted.Task.IsCompleted);
        Assert.Equal("Started for [redacted]", (await f.Detail(scope, snapshotId)).GetProperty("text").GetString());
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
        Assert.Equal(1, f.Identity.EndedSessions);
        AssertEmpty(await f.Call("session"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Open(scope));
    }

    private static Guid ReviewId(JsonElement state) =>
        state.GetProperty("pendingLink").GetProperty("reviewId").GetGuid();

    [Theory]
    [InlineData("WPF")]
    [InlineData("Avalonia")]
    [InlineData("Electron")]
    public async Task ColdLinkWaitsForAnExplicitMatchingConnectionAndFreshApproval(string candidate)
    {
        using var sender = Catalog(candidate);
        var scope = await sender.Connect();
        await sender.Open(scope);
        var link = (await sender.Call("share", new { scope, traceId = Child })).GetString();
        using var recipient = Catalog(candidate);
        var cold = await recipient.Call("resolve", new { link });
        var waiting = cold.GetProperty("waitingLinkId").GetGuid();
        AssertEmpty(cold);
        Assert.Equal(0, recipient.Identity.Prompts);
        Assert.DoesNotContain(Child.ToString(), cold.GetRawText());
        await Assert.ThrowsAsync<DesktopError>(() => recipient.Call("confirm", new { reviewId = waiting }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => recipient.Setup());
        var wrong = await Switch(recipient, Application.Id);
        Assert.Equal(waiting, wrong.GetProperty("waitingLinkId").GetGuid());
        Assert.Equal(JsonValueKind.Null, wrong.GetProperty("pendingLink").ValueKind);
        var matching = await Switch(recipient, Personal.Id, wrong.GetProperty("active").GetGuid());
        Assert.Equal(JsonValueKind.Null, matching.GetProperty("waitingLinkId").ValueKind);
        Assert.Equal(Child, matching.GetProperty("pendingLink").GetProperty("traceId").GetGuid());
        var reviewId = ReviewId(matching);
        Assert.NotEqual(waiting, reviewId);
        await Assert.ThrowsAsync<DesktopError>(() => recipient.Call("cancel", new { reviewId = waiting }));
        Assert.Empty(recipient.Api.Requests);
        var result = await recipient.Call("confirm", new { reviewId });
        Assert.Equal(Child, result.GetProperty("reopenTraceId").GetGuid());
        await Assert.ThrowsAsync<DesktopError>(() => recipient.Call("confirm", new { reviewId }));
        Assert.Empty(recipient.Api.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DismissalAndSignOutForgetAColdLink(bool cancel)
    {
        using var sender = new Fixture();
        var scope = await sender.Connect();
        await sender.Open(scope);
        var link = (await sender.Call("share", new { scope, traceId = Child })).GetString();
        using var recipient = new Fixture();
        var cold = await recipient.Call("resolve", new { link });
        var reviewId = cold.GetProperty("waitingLinkId").GetGuid();
        if (cancel) await recipient.Call("cancel", new { reviewId });
        else await recipient.Call("signout");
        await recipient.Connect();
        var state = await recipient.Call("session");
        Assert.Equal(JsonValueKind.Null, state.GetProperty("pendingLink").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("waitingLinkId").ValueKind);
    }

    [Fact]
    public async Task ASecondActivationOrStaleDecisionCannotChangeTheReviewedExecution()
    {
        using var f = new Fixture();
        var scope = await f.Connect();
        await f.Open(scope);
        var first = (await f.Call("share", new { scope, traceId = Parent })).GetString();
        var second = (await f.Call("share", new { scope, traceId = Child })).GetString();
        var review = await f.Call("resolve", new { link = first });
        var reviewId = ReviewId(review);
        Assert.Equal(Parent, review.GetProperty("pendingLink").GetProperty("traceId").GetGuid());
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("resolve", new { link = second }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm", new { reviewId, traceId = Child }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("cancel", new { reviewId = Guid.NewGuid() }));
        Assert.Equal(reviewId, ReviewId(await f.Call("session")));
        await f.Call("cancel", new { reviewId });
        var next = ReviewId(await f.Call("resolve", new { link = second }));
        Assert.NotEqual(reviewId, next);
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm", new { reviewId }));
        var opened = await f.Call("confirm", new { reviewId = next });
        Assert.Equal(Child, opened.GetProperty("reopenTraceId").GetGuid());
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
        await f.Call("cancel", new { reviewId = ReviewId(review) });
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        var retry = await f.Call("resolve", new {link});
        var confirmed = await f.Call("confirm", new { reviewId = ReviewId(retry) });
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
        f.Identity.Saved = Environment;
        var state = await f.Call("session");
        AssertEmpty(state);
        Assert.True(state.GetProperty("automation").GetBoolean());
        Assert.False(state.GetProperty("liveConfigured").GetBoolean());
        Assert.False(state.GetProperty("canSignIn").GetBoolean());
        Assert.False(state.GetProperty("canUseApplication").GetBoolean());
        Assert.False(state.GetProperty("savedEnvironment").GetBoolean());
        Assert.False(state.GetProperty("configLocked").GetBoolean());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("savedEnvironmentName").ValueKind);
        Assert.Equal(JsonValueKind.Null, state.GetProperty("environmentName").ValueKind);
        await Assert.ThrowsAsync<DesktopError>(() => f.Setup());
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Connect());
        await Assert.ThrowsAsync<DesktopError>(() => f.Connect("secret", remember: true));
        Assert.Equal(0, f.Identity.Prompts);
        Assert.Empty(f.Api.Requests);
    }
}
