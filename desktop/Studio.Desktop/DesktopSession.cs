using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Studio.Dataverse;
using Studio.Identity;

namespace Studio.Desktop;

// The host owns the only active lease. No target, credential or capability comes from a renderer or link.
internal sealed partial class DesktopSession : IDisposable
{
    private readonly object gate = new();
    private readonly IDesktopIdentity identity;
    private readonly HttpClient http;
    private readonly DataverseClient reader;
    private readonly string candidate;
    private readonly bool automation;
    private DesktopWorkspace? active;
    private CancellationTokenSource? connecting;
    private sealed record WaitingLink(Guid Id, string Target, Guid Row);
    private sealed record LinkReview(Guid Id, Guid Scope, Guid Row);
    private WaitingLink? waiting;
    private LinkReview? pending;
    private readonly CancellationTokenSource closing = new();
    private int generation;
    private bool disposed;
    internal bool AuditEnabled { get; init; } = DesktopIdentity.AuditEnabled;
    internal string? AuditDirectory { get; init; }
    internal nint Owner { get; set; }
    public event Action? Changed;

    internal DesktopSession(string candidate, string folder, string mode, bool localTest = false,
        string? sharedDirectory = null) : this(candidate,
        mode.Length > 0 ? DesktopIdentity.Offline(folder) : new DesktopIdentity(folder, localTest, sharedDirectory),
        new HttpClient(DataverseTransport.CreateHandler()) { Timeout = TimeSpan.FromSeconds(40) }, mode.Length > 0)
    {
        AuditDirectory = Path.Combine(sharedDirectory ?? folder, "audit");
    }

    internal DesktopSession(string candidate, IDesktopIdentity identity, HttpClient http, bool automation = false)
    {
        this.candidate = candidate;
        this.identity = identity;
        this.http = http;
        this.automation = automation;
        reader = new DataverseClient(http);
    }

    internal static string Scheme(string candidate) => candidate switch
    {
        "WPF" => "dsv-wpf", "Avalonia" => "dsv-avalonia", "Electron" => "dsv-electron",
        _ => "dsv-test"
    };

    private object State(Guid? reopen = null, string? error = null, string? sessionWarning = null)
    {
        // Listing refreshes the signed-out selection after another host updates the catalog.
        // Read the rest of the state only after the selection has been reconciled.
        var showSaved = !automation && !identity.ConfigLocked;
        var environments = showSaved ? identity.Environments : [];
        return new
        {
            candidate, smoke = automation, automation, active = active?.Scope, sessionWarning = sessionWarning ?? (showSaved ? identity.StorageWarning : null),
            environmentName = automation ? null : identity.EnvironmentName,
            liveConfigured = !automation && (identity.CanSignIn || identity.CanUseApplication),
            canSignIn = !automation && identity.CanSignIn,
            canUseApplication = !automation && identity.CanUseApplication,
            remembered = !automation && identity.Remembered,
            configLocked = !automation && identity.ConfigLocked,
            temporaryEnvironment = !automation && identity.TemporaryEnvironment,
            savedEnvironment = showSaved && identity.SavedEnvironment,
            savedEnvironmentName = showSaved ? identity.SavedEnvironmentName : null,
            environments,
            selectedEnvironmentId = showSaved && !identity.TemporaryEnvironment ? identity.SelectedEnvironmentId : null,
            workspaces = active == null ? [] : new[] { active.Display() },
            waitingLinkId = waiting?.Id,
            pendingLink = active != null && pending is { } p && p.Scope == active.Scope ? new
            {
                reviewId = p.Id, traceId = p.Row, name = active.Live.Target.Environment.Name,
                account = active.Live.Account, managed = false
            } : null,
            reopenTraceId = reopen, linkError = error
        };
    }

    private DesktopWorkspace Find(JsonElement body)
    {
        if (active == null || !body.TryGetProperty("scope", out var id) || id.GetGuid() != active.Scope)
            throw new DesktopError("This connection changed. Select the environment again.");
        return active;
    }

    private static string Text(JsonElement body, string key) =>
        body.GetProperty(key).GetString() ?? throw new DesktopError("Missing request field.");

    internal Task<object> RunAsync(string action, JsonElement body)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (body.ValueKind != JsonValueKind.Object || action != "connect" && body.TryGetProperty("setupMethod", out _) ||
                body.TryGetProperty("unmasked", out _) || body.TryGetProperty("accessLevel", out _))
                throw new DesktopError("Invalid request.");
            if (action == "audit" && !automation && AuditEnabled) return AuditAsync(Find(body), body);
            if (action is "search" or "open" or "detail") return TraceAsync(Find(body), action, body);
            if (action is "connect" or "removeEnvironment" or "forget")
            {
                var target = ConnectionTarget(action, body);
                if (action == "connect") return ConnectAsync(body, target);
                return Task.FromResult(ChangeSaved(action, body, target));
            }
            return Task.FromResult(Apply(action, body));
        }
    }

    // Only an opaque catalog ID can cross this boundary. Scope always describes the
    // workspace being left, never the environment to which the new lease will belong.
    private SavedEnvironmentInfo? ConnectionTarget(string action, JsonElement body)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in body.EnumerateObject())
        {
            var allowed = field.Name switch
            {
                "scope" or "environmentId" => true,
                "method" or "setupMethod" or "remember" => action == "connect",
                "live" => action != "removeEnvironment",
                _ => false
            };
            if (!allowed || !keys.Add(field.Name)) throw new DesktopError("Invalid connection request.");
        }
        static Guid Id(JsonElement field) =>
            field.ValueKind == JsonValueKind.String && field.TryGetGuid(out var id) && id != Guid.Empty
                ? id : throw new DesktopError("Invalid connection request.");

        if (automation) throw new DesktopError("Live connections are unavailable.");
        var byId = body.TryGetProperty("environmentId", out var id);
        if (body.TryGetProperty("scope", out var scope))
        {
            if (Id(scope) != active?.Scope)
                throw new DesktopError("This connection changed. Select the environment again.");
        }
        else if (active != null && (byId || action != "forget" || identity.SelectedEnvironmentId != null))
            throw new DesktopError("This connection changed. Select the environment again.");
        if (!byId) return null;
        if (identity.ConfigLocked) throw new DesktopError("This environment is managed.");
        var target = Id(id);
        return identity.Environments.FirstOrDefault(e => e.Id == target)
            ?? throw new DesktopError("This saved environment is unavailable. Refresh the list and try again.");
    }

    private object ChangeSaved(string action, JsonElement body, SavedEnvironmentInfo? target)
    {
        var current = target == null || !identity.TemporaryEnvironment && target.Id == identity.SelectedEnvironmentId;
        try
        {
            if (action == "removeEnvironment")
            {
                if (identity.ConfigLocked) throw new DesktopError("This environment is managed.");
                if (target != null) identity.RemoveEnvironment(target.Id);
                else
                {
                    var selected = identity.SelectedEnvironmentId;
                    if (!identity.SavedEnvironment || identity.Environments.Count > 1 || selected != identity.SelectedEnvironmentId)
                        throw new DesktopError("Select a saved environment to remove.");
                    identity.RemoveEnvironment();
                }
            }
            else
            {
                if (!body.TryGetProperty("live", out var live) || live.ValueKind != JsonValueKind.True ||
                    target is { Remembered: false })
                    throw new DesktopError("No stored credential.");
                if (target != null) identity.Forget(target.Id);
                else identity.Forget();
            }
        }
        catch (Exception e) when (IdentityError(e))
        {
            throw new DesktopError("Studio could not update this saved environment. Refresh the list and check Windows storage access.");
        }

        if (current && (target != null || action == "removeEnvironment" ||
            active?.Live.Application == true || identity.SelectedEnvironmentId != null))
            Clear();
        else
            generation++; // Invalidate a pending connection without disturbing the active investigation.
        return State();
    }

    private object Apply(string action, JsonElement body)
    {
        switch (action)
        {
            case "session": return State();
            case "cancelConnect":
                if (automation || body.EnumerateObject().Any()) throw new DesktopError("Invalid request.");
                connecting?.Cancel();
                return new { };
            case "maskDetails":
                var workspace = Find(body);
                if (!workspace.Unmasked || body.EnumerateObject().Count() != 1) throw new DesktopError("Invalid request.");
                workspace.CheckAccess(workspace.Scope);
                return ResetInvestigation(workspace.Live);
            case "signout":
                return State(sessionWarning: EndCurrent(signOut: true) ? null :
                    "The session ended, but Windows could not remove the saved sign-in. Use Forget or remove the environment to retry.");
            case "select": Find(body); return State();
            case "share": return Share(Find(body), body.GetProperty("traceId").GetGuid());
            case "resolve": return Resolve(Text(body, "link"));
            case "confirm" or "cancel":
                if (body.EnumerateObject().Count() != 1 || !body.TryGetProperty("reviewId", out var value) ||
                    value.ValueKind != JsonValueKind.String || !value.TryGetGuid(out var id) || id == Guid.Empty)
                    throw new DesktopError(Unavailable);
                if (action == "cancel" && waiting?.Id == id)
                {
                    waiting = null;
                    return State();
                }
                if (pending is not { } p || p.Id != id || active == null || p.Scope != active.Scope)
                    throw new DesktopError(Unavailable);
                if (action == "cancel")
                {
                    pending = null;
                    return State();
                }
                active.CheckAccess(p.Scope);
                return ResetInvestigation(active.Live, p.Row);
            default: throw new DesktopError("Unknown desktop operation.");
        }
    }

    // A visibility downgrade or an incoming link must invalidate every in-flight
    // detail read, even when the same user and environment remain connected.
    private object ResetInvestigation(LiveAccess lease, Guid? reopen = null)
    {
        Clear();
        identity.MaskDetails();
        active = new DesktopWorkspace(lease, identity.AccessLevel) { AuditEnabled = AuditEnabled };
        return State(reopen);
    }

    private static bool IdentityError(Exception e) => e is UnauthorizedAccessException or IOException
        or InvalidDataException or InvalidOperationException or CryptographicException;

    private bool EndCurrent(bool signOut = false)
    {
        try
        {
            if (signOut) identity.SignOut();
            else identity.EndSession();
            return true;
        }
        catch (Exception e) when (IdentityError(e)) { return false; }
        finally { Clear(); }
    }

    private void Clear(bool keepWaitingLink = false)
    {
        generation++;
        var before = active;
        pending = null;
        if (!keepWaitingLink) waiting = null;
        active = null;
        before?.Dispose();
    }

    internal void Expire()
    {
        lock (gate)
        {
            if (disposed || active == null || active.Live.Expires > DateTimeOffset.UtcNow) return;
            EndCurrent();
            Changed?.Invoke();
        }
    }

    private async Task<object> ConnectAsync(JsonElement body, SavedEnvironmentInfo? target)
    {
        if (Owner == 0 ||
            !body.TryGetProperty("method", out var selection) || selection.ValueKind != JsonValueKind.String ||
            !body.TryGetProperty("remember", out var preference) || preference.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !body.TryGetProperty("live", out var live) || live.ValueKind != JsonValueKind.True)
            throw new DesktopError("Invalid connection request.");
        var method = selection.GetString()!;
        var remember = preference.GetBoolean();
        string? setupMethod = null;
        if (body.TryGetProperty("setupMethod", out var preset))
        {
            if (method != "connectionString" || preset.ValueKind != JsonValueKind.String ||
                preset.GetString() is not ("discover" or "discoverBrowser" or "microsoft" or "browser" or "secret" or "installed" or "pfx"))
                throw new DesktopError("Invalid sign-in method for a new environment.");
            setupMethod = preset.GetString();
        }
        var allowed = method switch
        {
            // Trace access is selected in a native prompt. Only the saved target is supplied here.
            "saved" or "changeAccess" => !remember && target != null && (!target.Application || target.Remembered),
            "connectionString" => !remember && target == null && !identity.ConfigLocked,
            "reconnect" => !remember && target == null,
            "microsoft" or "browser" => target is not { Application: true },
            "secret" or "pfx" or "installed" => target is not { Application: false },
            _ => false
        };
        if (!allowed)
            throw new DesktopError("This connection cannot be opened.");
        if (connecting != null) throw new DesktopError("A connection is already in progress.");
        var attempt = generation;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(closing.Token, active?.Cancellation ?? default);
        connecting = lifetime;
        try
        {
            return await VerifyAndSwitchAsync(target, method, setupMethod, remember, attempt, lifetime.Token);
        }
        finally { lock (gate) connecting = null; }
    }

    private async Task<object> VerifyAndSwitchAsync(SavedEnvironmentInfo? target, string method, string? setupMethod,
        bool remember, int attempt, CancellationToken token)
    {
        LiveAccess verified;
        try
        {
            if (setupMethod != null)
                verified = await identity.SetupAsync(Owner, setupMethod, token);
            else if (target != null)
                verified = await identity.ConnectSavedAsync(Owner, target.Id, method, remember, token);
            else
                verified = await identity.ConnectAsync(Owner, method, remember, token);
        }
        catch (TimeoutException)
        {
            throw new DesktopError("The connection timed out. Try again. If the Microsoft account window did not appear, choose the browser sign-in option.");
        }
        catch (Exception ex) when (target != null && IdentityError(ex))
        {
            throw new DesktopError("Studio could not reconnect. Refresh your saved environments or choose another sign-in option.");
        }
        catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException))
        {
            throw new DesktopError(ex.Message);
        }
        lock (gate)
        {
            token.ThrowIfCancellationRequested();
            if (disposed || attempt != generation || verified.Expires <= DateTimeOffset.UtcNow)
                throw new DesktopError(Unavailable);
            // A different host can replace the remembered Microsoft account. Changing
            // access on the current entry must not silently switch the investigator.
            if (method == "changeAccess" && active != null && target?.Id == identity.SelectedEnvironmentId &&
                verified.Target.UserId != active.Live.Target.UserId)
                throw new DesktopError("The saved sign-in uses a different account. Reconnect with the intended account before changing trace access.");
            try { identity.Accept(verified); }
            catch (Exception e) when (IdentityError(e))
            { throw new DesktopError("Studio could not save or switch environments. Refresh the list and check Windows storage access."); }
            Clear(keepWaitingLink: true);
            if (identity.ConfigLocked) identity.MaskDetails();
            active = new DesktopWorkspace(verified, identity.AccessLevel) { AuditEnabled = AuditEnabled };
            if (waiting is { } request && request.Target == Reference(active))
            {
                waiting = null;
                pending = new(Guid.NewGuid(), active.Scope, request.Row);
            }
            return State();
        }
    }

    private const string Unavailable = "Investigation unavailable. Sign in to the matching environment and review the link again.";

    private static string Reference(DesktopWorkspace tab)
    {
        var env = tab.Live.Target.Environment;
        var binding = $"v1|commercial|{env.TenantId:N}|{env.OrganizationId:N}|{env.ResourceOrigin.GetLeftPart(UriPartial.Authority)}|direct";
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(binding)));
    }

    private string Share(DesktopWorkspace tab, Guid row)
    {
        tab.CheckAccess(tab.Scope);
        if (tab.Snapshot is not { } snapshot || !snapshot.Rows.ContainsKey(row) || snapshot.Until <= DateTimeOffset.UtcNow)
            throw new DesktopError("Select the trace again to share.");
        return $"{Scheme(candidate)}://trace/{Reference(tab)}/live/{row:D}";
    }

    private object Resolve(string link)
    {
        // A second activation must never replace an approval that is on screen.
        if (automation || connecting != null || pending != null || waiting != null)
            throw new DesktopError(Unavailable);
        if (link.Length >= 512) return State(error: Unavailable);
        var parts = link.Split('/');
        if (parts.Length != 6 || parts[0] is not ("dsv-wpf:" or "dsv-avalonia:" or "dsv-electron:") ||
            parts[1] != "" || parts[2] != "trace" || parts[3].Length != 64 ||
            !parts[3].All(char.IsAsciiHexDigitLower) || parts[4] != "live" ||
            !Guid.TryParseExact(parts[5], "D", out var row) || row == Guid.Empty)
            return State(error: Unavailable);
        if (active == null)
        {
            waiting = new(Guid.NewGuid(), parts[3], row);
            return State();
        }
        if (parts[3] != Reference(active)) return State(error: Unavailable);
        active.CheckAccess(active.Scope);
        pending = new(Guid.NewGuid(), active.Scope, row);
        return State();
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            closing.Cancel();
            Clear();
            identity.Dispose();
            http.Dispose();
            closing.Dispose();
        }
    }
}
