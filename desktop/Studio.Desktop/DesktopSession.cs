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
    private (Guid Scope, Guid Row)? pending;
    private readonly CancellationTokenSource closing = new();
    private int generation;
    private bool disposed;
    internal nint Owner { get; set; }
    public event Action? Changed;

    internal DesktopSession(string candidate, string folder, string mode, bool localTest = false) : this(candidate,
        mode.Length > 0 ? DesktopIdentity.Offline(folder) : new DesktopIdentity(folder, localTest),
        new HttpClient(DataverseTransport.CreateHandler()) { Timeout = TimeSpan.FromSeconds(40) }, mode.Length > 0) { }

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

    private object State(Guid? reopen = null, string? error = null) => new
    {
        candidate, smoke = automation, automation, active = active?.Scope,
        environmentName = automation ? null : identity.EnvironmentName,
        liveConfigured = !automation && (identity.CanSignIn || identity.CanUseApplication),
        canSignIn = !automation && identity.CanSignIn,
        canUseApplication = !automation && identity.CanUseApplication,
        remembered = !automation && identity.Remembered,
        configLocked = !automation && identity.ConfigLocked,
        temporaryEnvironment = !automation && identity.TemporaryEnvironment,
        savedEnvironment = !automation && identity.SavedEnvironment,
        savedEnvironmentName = automation ? null : identity.SavedEnvironmentName,
        workspaces = active == null ? [] : new[] { active.Display() },
        pendingLink = active != null && pending is { } p && p.Scope == active.Scope ? new
        {
            name = active.Live.Target.Environment.Name, account = active.Live.Account, managed = false
        } : null,
        reopenTraceId = reopen, linkError = error
    };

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
            if (body.ValueKind != JsonValueKind.Object) throw new DesktopError("Invalid request.");
            if (action is "search" or "open" or "detail") return TraceAsync(Find(body), action, body);
            if (action is "connect" or "removeEnvironment")
            {
                var keys = new HashSet<string>(StringComparer.Ordinal);
                if (body.EnumerateObject().Any(p => !keys.Add(p.Name)) ||
                    body.TryGetProperty("scope", out var token) && (token.ValueKind != JsonValueKind.String || !token.TryGetGuid(out _)))
                    throw new DesktopError("Invalid connection request.");
            }
            if (action == "connect") return ConnectAsync(body);
            return Task.FromResult(Apply(action, body));
        }
    }

    private object Apply(string action, JsonElement body)
    {
        switch (action)
        {
            case "session": return State();
            case "signout": identity.SignOut(); Clear(); break;
            case "select": Find(body); break;
            case "removeEnvironment":
                if (automation || identity.ConfigLocked || !identity.SavedEnvironment ||
                    body.EnumerateObject().Any(p => p.Name != "scope")) throw new DesktopError("No saved environment.");
                if (active != null || body.TryGetProperty("scope", out _)) Find(body);
                try { identity.RemoveEnvironment(); }
                catch (Exception e) when (e is UnauthorizedAccessException or IOException)
                { throw new DesktopError("Windows could not remove this saved environment. Check storage access."); }
                Clear();
                break;
            case "forget":
                if (automation || !body.GetProperty("live").GetBoolean()) throw new DesktopError("No stored credential.");
                identity.Forget();
                if (active?.Live.Application == true) Clear();
                break;
            case "share": return Share(Find(body), body.GetProperty("traceId").GetGuid());
            case "resolve": return Resolve(Text(body, "link"));
            case "confirm":
                var selection = pending;
                pending = null;
                if (selection is not { } p || active == null || p.Scope != active.Scope) throw new DesktopError(Unavailable);
                active.CheckAccess(p.Scope);
                var lease = active.Live;
                Clear();
                active = new DesktopWorkspace(lease, identity.AccessLevel);
                return State(p.Row);
            case "cancel": break;
            default: throw new DesktopError("Unknown desktop operation.");
        }
        pending = null;
        return State();
    }

    private void Clear()
    {
        generation++;
        var before = active;
        pending = null;
        active = null;
        before?.Dispose();
    }

    internal void Expire()
    {
        lock (gate)
        {
            if (disposed || active == null || active.Live.Expires > DateTimeOffset.UtcNow) return;
            identity.SignOut();
            Clear();
            Changed?.Invoke();
        }
    }

    private async Task<object> ConnectAsync(JsonElement body)
    {
        if (automation || Owner == 0 ||
            !body.TryGetProperty("method", out var selection) || selection.ValueKind != JsonValueKind.String ||
            !body.TryGetProperty("remember", out var preference) || preference.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !body.TryGetProperty("live", out var live) || live.ValueKind != JsonValueKind.True)
            throw new DesktopError("Invalid connection request.");
        var method = selection.GetString()!;
        var remember = preference.GetBoolean();
        if (body.EnumerateObject().Any(p => p.Name is not ("live" or "scope" or "method" or "remember")) ||
            method == "connectionString" && (remember || identity.ConfigLocked) ||
            method is not ("secret" or "pfx" or "installed" or "microsoft" or "browser" or "reconnect" or "connectionString"))
            throw new DesktopError("This connection cannot be opened.");
        if (active != null || body.TryGetProperty("scope", out _))
            Find(body);
        var attempt = generation;
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(closing.Token, active?.Cancellation ?? default);
        LiveAccess verified;
        try
        {
            verified = await identity.ConnectAsync(Owner, method, remember, lifetime.Token);
        }
        catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException))
        {
            throw new DesktopError(ex.Message);
        }
        lock (gate)
        {
            lifetime.Token.ThrowIfCancellationRequested();
            if (disposed || attempt != generation || verified.Expires <= DateTimeOffset.UtcNow)
                throw new DesktopError(Unavailable);
            try { identity.Accept(verified); }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException or InvalidDataException)
            { throw new DesktopError("Windows could not save this environment. Try a session-only connection."); }
            Clear();
            active = new DesktopWorkspace(verified, identity.AccessLevel);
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
        pending = null;
        var parts = link.Split('/');
        if (active == null || parts.Length != 6 || parts[0] is not ("dsv-wpf:" or "dsv-avalonia:" or "dsv-electron:") ||
            parts[1] != "" || parts[2] != "trace" || parts[3] != Reference(active) || parts[4] != "live" ||
            !Guid.TryParseExact(parts[5], "D", out var row) || row == Guid.Empty)
            return State(error: Unavailable);
        active.CheckAccess(active.Scope);
        pending = (active.Scope, row);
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
