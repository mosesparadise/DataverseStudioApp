using System.Text.Json;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed partial class DesktopSessionTests
{
    private static Fixture Catalog(string candidate = "WPF", bool automation = false)
    {
        var f = new Fixture(automation: automation, candidate: candidate);
        f.Identity.Catalog.AddRange([Personal, Application]);
        return f;
    }

    private static Task<JsonElement> Switch(Fixture f, Guid environmentId, Guid? scope = null,
        string method = "saved", bool remember = false) => f.Call("connect", scope == null
            ? new { environmentId, method, remember, live = true }
            : new { environmentId, method, remember, live = true, scope });

    [Theory]
    [InlineData("WPF")]
    [InlineData("Avalonia")]
    [InlineData("Electron")]
    public async Task SavedSwitchCreatesOneFreshWorkspaceWithTheVerifiedTargetAccess(string candidate)
    {
        using var f = Catalog(candidate);
        var initial = await f.Call("session");
        AssertEmpty(initial);
        Assert.Equal(Personal.Id, initial.GetProperty("selectedEnvironmentId").GetGuid());
        var entries = initial.GetProperty("environments");
        Assert.Equal(2, entries.GetArrayLength());
        Assert.Equal(Personal.Host, entries[0].GetProperty("host").GetString());
        Assert.Equal(Personal.ClientId, entries[0].GetProperty("clientId").GetGuid());
        Assert.True(entries[0].GetProperty("browser").GetBoolean());
        Assert.True(entries[1].GetProperty("application").GetBoolean());
        Assert.True(entries[1].GetProperty("remembered").GetBoolean());
        Assert.Equal(8, entries[1].EnumerateObject().Count());

        var first = await Switch(f, Personal.Id);
        var scope = first.GetProperty("active").GetGuid();
        var snapshot = await f.Open(scope);
        var link = (await f.Call("share", new { scope, traceId = Child })).GetString();
        await f.Call("resolve", new { link });
        f.Api.DelayDetail = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = f.Detail(scope, snapshot);
        await f.Api.DetailStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        var second = await Switch(f, Application.Id, scope);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        var next = second.GetProperty("active").GetGuid();
        Assert.NotEqual(scope, next);
        Assert.Equal(Application.Id, second.GetProperty("selectedEnvironmentId").GetGuid());
        Assert.Equal((Application.Id, "saved", false), f.Identity.LastSavedAttempt);
        var workspace = Assert.Single(second.GetProperty("workspaces").EnumerateArray());
        Assert.Equal(Other.TenantId, workspace.GetProperty("tenantId").GetGuid());
        Assert.Equal(Other.OrganizationId, workspace.GetProperty("organizationId").GetGuid());
        Assert.Equal("direct", workspace.GetProperty("method").GetString());
        Assert.False(workspace.GetProperty("capabilities").GetProperty("detail").GetBoolean());
        var count = f.Api.Requests.Count;
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("confirm"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(next, snapshot));
        Assert.Equal(JsonValueKind.String, (await f.Call("resolve", new { link })).GetProperty("linkError").ValueKind);
        Assert.Equal(count, f.Api.Requests.Count);

        var back = await Switch(f, Personal.Id, next);
        Assert.Equal(Personal.Id, back.GetProperty("selectedEnvironmentId").GetGuid());
        Assert.NotEqual(scope, back.GetProperty("active").GetGuid());
        Assert.True(back.GetProperty("workspaces")[0].GetProperty("capabilities").GetProperty("detail").GetBoolean());
        Assert.Equal(0, f.Identity.Prompts);
    }

    [Theory]
    [InlineData("WPF")]
    [InlineData("Avalonia")]
    [InlineData("Electron")]
    public async Task ChangingTraceAccessUsesOnlyTheNativeSelectionAndStartsAFreshWorkspace(string candidate)
    {
        using var f = Catalog(candidate);
        await f.Call("forget", new { environmentId = Personal.Id, live = true });
        var first = await Switch(f, Personal.Id, method: "changeAccess");
        Assert.Equal((Personal.Id, "changeAccess", false), f.Identity.LastSavedAttempt);
        var scope = first.GetProperty("active").GetGuid();
        var snapshot = await f.Open(scope);

        // The native identity owns the new setting, not the caller.
        f.Identity.Catalog[0] = Personal with { AccessLevel = "Metadata", Remembered = false };
        var next = await Switch(f, Personal.Id, scope, "changeAccess");
        var current = next.GetProperty("active").GetGuid();
        Assert.NotEqual(scope, current);
        Assert.False(next.GetProperty("workspaces")[0].GetProperty("capabilities").GetProperty("detail").GetBoolean());
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(current, snapshot));

        var switched = await Switch(f, Application.Id, current, "changeAccess");
        Assert.Equal((Application.Id, "changeAccess", false), f.Identity.LastSavedAttempt);
        Assert.Equal(Application.Id, switched.GetProperty("selectedEnvironmentId").GetGuid());
    }

    [Fact]
    public async Task ChangingAccessOnAnActiveEntryCannotSilentlySwitchTheCaller()
    {
        using var f = Catalog();
        var scope = (await Switch(f, Personal.Id)).GetProperty("active").GetGuid();
        var snapshot = await f.Open(scope);
        f.Identity.SavedCaller = Guid.NewGuid();
        var error = await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id, scope, "changeAccess"));
        Assert.Contains("different account", error.Message);
        Assert.Equal(scope, (await f.Call("session")).GetProperty("active").GetGuid());
        Assert.Equal("available", (await f.Detail(scope, snapshot)).GetProperty("state").GetString());
    }

    [Fact]
    public async Task ChangingTraceAccessRequiresAnEligibleSavedTargetAndCurrentScope()
    {
        using var f = Catalog();
        const string method = "changeAccess";
        await f.Call("forget", new { environmentId = Application.Id, live = true });
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Application.Id, method: method));
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id, method: method, remember: true));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect", new { method, live = true, remember = false }));
        var scope = await f.Connect();
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id, method: method));
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id, Guid.NewGuid(), method));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect",
            new { method, scope, environmentId = Personal.Id, live = true, remember = false, accessLevel = "Detail" }));
        Assert.Null(f.Identity.LastSavedAttempt);
        Assert.Equal(scope, (await f.Call("session")).GetProperty("active").GetGuid());
    }

    [Theory]
    [InlineData("removeEnvironment")]
    [InlineData("forget")]
    public async Task InactiveChangeRetainsSnapshotAndPendingLinkWhileActiveChangeClosesSession(string action)
    {
        using var f = Catalog();
        var scope = (await Switch(f, Personal.Id)).GetProperty("active").GetGuid();
        var snapshot = await f.Open(scope);
        var link = (await f.Call("share", new { scope, traceId = Child })).GetString();
        await f.Call("resolve", new { link });
        Task<JsonElement> Change(Guid environmentId) => f.Call(action, action == "forget"
            ? new { environmentId, scope, live = true } : new { environmentId, scope });
        var inactive = await Change(Application.Id);
        Assert.Equal(scope, inactive.GetProperty("active").GetGuid());
        Assert.Equal(JsonValueKind.Object, inactive.GetProperty("pendingLink").ValueKind);
        Assert.Equal("available", (await f.Detail(scope, snapshot)).GetProperty("state").GetString());
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Application.Id, scope));
        if (action == "forget") Assert.False(f.Identity.Catalog.Single(e => e.Id == Application.Id).Remembered);
        else Assert.Equal(Personal.Id, Assert.Single(f.Identity.Catalog).Id);
        AssertEmpty(await Change(Personal.Id));
        await Assert.ThrowsAsync<DesktopError>(() => f.Open(scope));
    }

    [Theory]
    [InlineData("microsoft", false)]
    [InlineData("browser", false)]
    [InlineData("secret", true)]
    [InlineData("pfx", true)]
    [InlineData("installed", true)]
    public async Task CanUpdateAnUnrememberedTargetUsingItsOwnSignInMethods(string method, bool app)
    {
        using var f = Catalog();
        var target = app ? Application : Personal;
        await f.Call("forget", new { environmentId = target.Id, live = true });
        if (app) await Assert.ThrowsAsync<DesktopError>(() => Switch(f, target.Id));
        else
        {
            await Switch(f, target.Id);
            Assert.Equal((target.Id, "saved", false), f.Identity.LastSavedAttempt);
            await f.Call("signout");
        }
        var state = await Switch(f, target.Id, method: method, remember: true);
        Assert.Equal(target.Id, state.GetProperty("selectedEnvironmentId").GetGuid());
        Assert.Equal((target.Id, method, true), f.Identity.LastSavedAttempt);
    }

    [Fact]
    public async Task CrossHostRefreshUpdatesTheSignedOutSelectionBeforeEmittingItsSummary()
    {
        using var f = Catalog();
        f.Identity.Saved = Environment;
        f.Identity.Catalog.Remove(Personal);
        f.Identity.SelectOnRefresh = Other;
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment"));
        f.Identity.Saved = f.Identity.Current = Environment;
        var state = await f.Call("session");
        AssertEmpty(state);
        Assert.Equal(Application.Id, state.GetProperty("selectedEnvironmentId").GetGuid());
        Assert.Equal(Other.Name, state.GetProperty("environmentName").GetString());
        Assert.Equal(Other.Name, state.GetProperty("savedEnvironmentName").GetString());
        Assert.Equal(Application.Id, Assert.Single(f.Identity.Catalog).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailingCredentialCleanupCannotLeaveAnActiveTraceWorkspace(bool revoked)
    {
        using var f = Catalog();
        var scope = (await Switch(f, Personal.Id)).GetProperty("active").GetGuid();
        var snapshot = await f.Open(scope);
        f.Identity.FailToSignOut = true;
        if (revoked)
        {
            f.Api.CurrentUser = Org;
            await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
            Assert.Equal(1, f.Identity.EndedSessions);
        }
        else
        {
            var state = await f.Call("signout");
            AssertEmpty(state);
            Assert.Contains("Forget", state.GetProperty("sessionWarning").GetString());
        }
        AssertEmpty(await f.Call("session"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Detail(scope, snapshot));
    }

    [Theory]
    [InlineData("saved")]
    [InlineData("changeAccess")]
    public async Task FailedSavedSwitchKeepsThePreviousSnapshotAndDoesNotExposeProviderErrors(string method)
    {
        using var f = Catalog();
        var scope = await f.Connect();
        var snapshot = await f.Open(scope);
        f.Identity.FailToConnect = true;
        var error = await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Application.Id, scope, method));
        Assert.DoesNotContain(Marker, error.Message);
        Assert.Equal("available", (await f.Detail(scope, snapshot)).GetProperty("state").GetString());
        f.Identity.FailToConnect = false;
        f.Identity.DelayConnect = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var delayed = Switch(f, Application.Id, scope, method);
        AssertEmpty(await f.Call("signout"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => delayed.WaitAsync(TimeSpan.FromSeconds(5)));
        AssertEmpty(await f.Call("session"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SmokeAndManagedSessionsHideTheCatalogAndDenyAccessById(bool automation)
    {
        using var f = Catalog(automation: automation);
        f.Identity.ConfigLocked = !automation;
        var state = await f.Call("session");
        Assert.Empty(state.GetProperty("environments").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("selectedEnvironmentId").ValueKind);
        var environmentId = Application.Id;
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, environmentId));
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, environmentId, method: "changeAccess"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("forget", new { environmentId, live = true }));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment", new { environmentId }));
        Assert.Null(f.Identity.LastSavedAttempt);
        Assert.Equal(2, f.Identity.Catalog.Count);
    }

    [Fact]
    public async Task RejectsUnknownOrAmbiguousEnvironmentTargetsAndInvalidAuthenticationCombinations()
    {
        using var f = Catalog();
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("removeEnvironment"));
        await Assert.ThrowsAsync<DesktopError>(() => f.Call("connect", new { method = "saved", live = true, remember = false }));
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Guid.NewGuid()));
        await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Application.Id, remember: true));
        foreach (var method in new[] { "connectionString", "reconnect", "microsoft", "browser" })
            await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Application.Id, method: method));
        foreach (var method in new[] { "connectionString", "reconnect", "secret", "installed", "pfx" })
            await Assert.ThrowsAsync<DesktopError>(() => Switch(f, Personal.Id, method: method));
        Assert.Null(f.Identity.LastSavedAttempt);
        Assert.Equal(0, f.Identity.Prompts);
    }

    [Theory]
    [InlineData("connect")]
    [InlineData("forget")]
    [InlineData("removeEnvironment")]
    public async Task CatalogRequestsRequireUniqueFieldsAndCurrentScope(string action)
    {
        using var f = Catalog();
        var current = await f.Connect();
        var body = new Dictionary<string, object?> { ["environmentId"] = Application.Id };
        if (action != "removeEnvironment") body["live"] = true;
        if (action == "connect")
        {
            body["method"] = "saved";
            body["remember"] = false;
        }
        await Assert.ThrowsAsync<DesktopError>(() => f.Call(action, body));
        body["scope"] = Guid.NewGuid();
        await Assert.ThrowsAsync<DesktopError>(() => f.Call(action, body));
        body["scope"] = current;
        var duplicate = JsonSerializer.Serialize(body).Insert(1, $"\"environmentId\":\"{Personal.Id}\",");
        using var invalid = JsonDocument.Parse(duplicate);
        await Assert.ThrowsAsync<DesktopError>(() => f.Session.RunAsync(action, invalid.RootElement));
        foreach (var extra in new[] { "url", "clientId", "secret", "tenantId", "accessLevel" })
        {
            body[extra] = Marker;
            var error = await Assert.ThrowsAsync<DesktopError>(() => f.Call(action, body));
            Assert.DoesNotContain(Marker, error.Message);
            body.Remove(extra);
        }
        foreach (var id in new object?[] { null, "", Guid.Empty, Guid.NewGuid(), 1, "not-a-guid" })
        {
            body["environmentId"] = id;
            await Assert.ThrowsAsync<DesktopError>(() => f.Call(action, body));
        }
        Assert.Null(f.Identity.LastSavedAttempt);
        Assert.Equal(current, (await f.Call("session")).GetProperty("active").GetGuid());
        Assert.Equal(2, f.Identity.Catalog.Count);
        Assert.All(f.Identity.Catalog, e => Assert.True(e.Remembered));
    }
}
