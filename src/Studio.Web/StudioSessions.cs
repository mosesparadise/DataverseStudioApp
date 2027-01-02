using Studio.Dataverse;

namespace Studio.Web;

// One lock protects short state transitions, including local card replacement. Never hold it over HTTP.
internal sealed partial class StudioSessions(TimeProvider clock, EnvironmentCards cards,
    DataverseClient dataverse, IConfiguration config, StudioSettings settings,
    ApplicationStore? applications = null, IApplicationTokens? tokens = null,
    IHostEnvironment? host = null, DisabledApplicationCleanup? cleanup = null, AuditStore? audits = null) : BackgroundService
{
    public const string Cookie = "__Host-studio";
    private readonly Lock gate = new();
    private readonly Dictionary<string, BrowserSession> sessions = [];
    private const int OwnerLimit = 1024;
    private const int AnonymousLimit = 256;
    internal const int AnonymousPerAddress = 16;
    private DateTimeOffset Now => clock.GetUtcNow();
    private static readonly CookieOptions CookieOptions = new()
    { Secure = true, HttpOnly = true, SameSite = SameSiteMode.None, Path = "/", IsEssential = true };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            lock (gate)
            {
                foreach (var session in sessions.Values.ToArray())
                {
                    if (session.Expires <= Now) End(session);
                    else foreach (var tab in session.Tabs.Values) Expire(tab);
                }
            }
    }

    private void Expire(Workspace tab)
    {
        if (tab.Application?.Expires <= Now) { tab.CancelPending(); tab.Error = "Application review expired. Verify again."; }
        if (tab.Flow?.Expires <= Now) { tab.Flow = null; tab.Error = "Sign-in expired. Start again."; }
        if (tab.Flow?.Receipt?.Expires <= Now) tab.Flow.Receipt = null;
        if (tab.Active?.Snapshot?.Expires <= Now) tab.Active.Snapshot = null;
    }

    private void End(BrowserSession session)
    {
        sessions.Remove(session.Id);
        session.Revoke();
    }

    private BrowserSession? Find(HttpContext context)
    {
        var id = context.Request.Cookies[Cookie];
        if (id == null || !sessions.TryGetValue(id, out var session)) return null;
        if (session.Expires > Now) return session;
        End(session);
        return null;
    }

    // Bound unauthenticated state separately. Use the transport peer only, never a
    // forwarded header supplied by a caller. Only idle landing pages are replaceable.
    private BrowserSession AdmitAnonymous(HttpContext context)
    {
        var now = Now;
        var peer = context.Connection.RemoteIpAddress;
        if (peer?.IsIPv4MappedToIPv6 == true) peer = peer.MapToIPv4();
        var pending = sessions.Values.Where(s => s.Owner == null).ToArray();
        var samePeer = pending.Where(s => Equals(s.AnonymousSource, peer)).ToArray();
        var full = samePeer.Length >= AnonymousPerAddress ? samePeer :
            pending.Length >= AnonymousLimit ? pending : null;
        if (full != null)
        {
            var idle = full.Where(s => s.Expires <= now || s.Tabs.Values.All(t => t.Flow == null || t.Flow.Expires <= now))
                .MinBy(s => s.Expires);
            if (idle == null) throw new StudioError(429, "busy", "Sign-in capacity reached. Try again later.");
            End(idle);
        }
        return new BrowserSession(now.AddHours(1)) { AnonymousSource = peer, AnonymousUntil = now.AddMinutes(10) };
    }

    private void MakeTabRoom(BrowserSession browser)
    {
        if (browser.Tabs.Count < 32) return;
        foreach (var tab in browser.Tabs.Values) Expire(tab);
        var cutoff = Now.AddMinutes(-10);
        var idle = browser.Tabs.Values
            .Where(t => t.Flow == null && t.Application == null && (t.Active == null || t.LastUsed <= cutoff))
            .OrderBy(t => t.Active != null).ThenBy(t => t.LastUsed).FirstOrDefault();
        if (idle == null) throw new StudioError(429, "tab_limit", "Disconnect an unused tab and try again.");
        idle.Close();
        browser.Tabs.Remove(idle.Id);
    }

    public Workspace Resolve(HttpContext context, bool bootstrap = false, bool anonymous = false)
    {
        var headers = context.Request.Headers;
        if (!Guid.TryParseExact(headers["X-Studio-Tab"], "D", out var id) || id == Guid.Empty)
            throw StudioError.Invalid();
        lock (gate)
        {
            var browser = Find(context);
            if (browser == null)
            {
                if (!bootstrap) throw StudioError.SignIn();
                browser = AdmitAnonymous(context);
                sessions.Add(browser.Id, browser);
                context.Response.Cookies.Append(Cookie, browser.Id, CookieOptions);
            }
            if (!bootstrap && (headers["X-CSRF"].ToString() != browser.Csrf ||
                headers.Origin.Count > 0 && headers.Origin.ToString() != settings.Origin))
                throw new StudioError(403, "csrf", "Refresh Studio before trying again.");
            if (!anonymous && !bootstrap && browser.Owner == null) throw StudioError.SignIn();
            if (!browser.Tabs.TryGetValue(id, out var tab))
            {
                if (!bootstrap) throw StudioError.Changed();
                MakeTabRoom(browser);
                browser.Tabs.Add(id, tab = new(browser, id));
            }
            Expire(tab);
            tab.LastUsed = Now;
            return tab;
        }
    }

    private void Check(Workspace tab)
    {
        var session = tab.Browser;
        if (session.Expires <= Now || !sessions.ContainsKey(session.Id) || session.Tabs.GetValueOrDefault(tab.Id) != tab)
            throw StudioError.SignIn();
        Expire(tab);
    }

    private void Check(SignInFlow flow)
    {
        Check(flow.Tab);
        if (flow.Tab.Flow != flow) throw StudioError.Changed();
    }

    private Capabilities Grants(DataverseEnvironment target)
    {
        // Use only the resource tenant and organization verified by discovery and WhoAmI.
        // An explicit tenant restriction always limits an environment-specific grant.
        var tenant = config[$"Studio:TenantAccess:{target.TenantId:D}"];
        var environment = config[$"Studio:EnvironmentAccess:{target.TenantId:D}:{target.OrganizationId:D}"];
        var policy = environment ?? tenant;
        var classify = policy is "Classify" or "Detail" && tenant is null or "Classify" or "Detail";
        var detail = policy == "Detail" && tenant is null or "Detail";
        return new(classify, detail);
    }

    public object Describe(Workspace tab)
    {
        lock (gate)
        {
            Check(tab);
            var browser = tab.Browser;
            var owner = browser.Owner;
            Recheck(tab);
            var active = tab.Active;
            var error = tab.Error;
            tab.Error = null;
            return new
            {
                configured = settings.Configured,
                auditEnabled = config.GetValue<bool>("Studio:Audit:Enabled"),
                authenticated = owner != null,
                expiresInMs = Math.Max(0L, (long)(browser.Expires - Now).TotalMilliseconds),
                csrf = browser.Csrf,
                owner = owner == null ? null : new { owner.Name, owner.TenantId, owner.ObjectId },
                applications = Options(owner),
                environments = owner == null ? [] : cards.Read(owner).Select(c => Summary(Preferred(tab, c))).ToArray(),
                active = active == null ? null : ActiveCard(active),
                pending = Pending(tab),
                error
            };
        }
    }

    public SignInFlow Begin(Workspace tab, BeginRequest? request)
    {
        lock (gate)
        {
            Check(tab);
            if (!settings.Configured) throw new StudioError(503, "setup", "Configure both Studio applications first.");
            if (request != null && tab.Browser.Owner == null) throw StudioError.SignIn();
            var tenant = request?.TenantId;
            SavedCard? saved = null;
            Identity? expected = null;
            Guid? expectedUser = null;
            if (request == null)
            {
                if (tab.Browser.Owner != null) throw StudioError.Changed();
                tab.Browser.AnonymousUntil = Now.AddMinutes(10);
            }
            else if (request.Id is { } id)
            {
                if (tenant != null || request.Intent is not ("open" or "switch" or "reconnect")) throw StudioError.Invalid();
                saved = cards.Get(tab.Owner, id);
                tenant = saved.Target.TenantId;
                if (request.Intent != "switch")
                {
                    var preferred = Preferred(tab, saved);
                    if (preferred.Method != "microsoft") throw StudioError.Changed();
                    expected = preferred.Account;
                    expectedUser = preferred.UserId;
                }
            }
            else if (tenant == null || tenant == Guid.Empty || tenant == StudioAuth.Personal || request.Intent != null)
                throw StudioError.Invalid();
            tab.Error = null;
            tab.CancelPending();
            return tab.Flow = new(tab, Now.AddMinutes(10), tenant, saved, expected, expectedUser);
        }
    }

    public SignInFlow Consume(HttpContext context, string? ticket, string? scheme = null)
    {
        lock (gate)
        {
            var browser = Find(context) ?? throw StudioError.SignIn();
            var flow = browser.Tabs.Values.Select(t => t.Flow).SingleOrDefault(f => f != null && f.Ticket == ticket)
                       ?? throw StudioError.Changed();
            Check(flow);
            if (scheme == null && !flow.Challenged) flow.Challenged = true;
            else if (scheme == flow.Scheme && flow.Challenged && !flow.Redeemed) flow.Redeemed = true;
            else throw StudioError.Changed();
            return flow;
        }
    }

    public void Failed(HttpContext context, string? ticket, string error)
    {
        lock (gate)
        {
            var tab = Find(context)?.Tabs.Values.SingleOrDefault(t => t.Flow != null && t.Flow.Ticket == ticket);
            if (tab == null) return;
            tab.Flow = null;
            tab.Error = error;
        }
    }

    public void SignedIn(HttpContext context, SignInFlow flow, Identity owner)
    {
        lock (gate)
        {
            Check(flow);
            var browser = flow.Tab.Browser;
            if (flow.TenantId != null || !flow.Redeemed || browser.Owner != null || Find(context) != browser)
                throw StudioError.Changed();
            if (sessions.Values.Count(s => s.Owner != null && s.Expires > Now) >= OwnerLimit)
                throw new StudioError(429, "busy", "Signed-in capacity reached. Try again later.");
            End(browser);
            var replacement = new BrowserSession(Now.AddHours(1)) { Owner = owner };
            sessions.Add(replacement.Id, replacement);
            context.Response.Cookies.Append(Cookie, replacement.Id, CookieOptions);
        }
    }

    public void Logout(Workspace tab, HttpContext context)
    {
        lock (gate)
        {
            Check(tab);
            End(tab.Browser);
            context.Response.Cookies.Delete(Cookie, CookieOptions);
        }
    }

    public void Cancel(Workspace tab, bool disconnect = false)
    {
        lock (gate)
        {
            Check(tab);
            if (disconnect) tab.Close();
            else tab.CancelPending();
        }
    }

    public void Forget(Workspace tab, Guid cardId)
    {
        lock (gate)
        {
            Check(tab);
            var owner = tab.Owner;
            var entry = cards.Get(owner, cardId);
            if (applications != null)
                applications.ForgetEnvironment(owner, entry.Target.TenantId, entry.Target.OrganizationId);
            else cleanup?.Forget(owner, entry);
            cards.Forget(owner, cardId);
            foreach (var browser in sessions.Values.Where(b => b.Owner?.Key == owner.Key))
                foreach (var other in browser.Tabs.Values)
                {
                    if (other.Active?.CardId == cardId) other.Close();
                    if (other.Interrupted?.Id == cardId) other.Interrupted = null;
                    if (other.Application is { } candidate && candidate.Tenant == entry.Target.TenantId &&
                        candidate.Origin == entry.Target.ResourceOrigin) other.CancelPending();
                    if (other.Flow?.TenantId == entry.Target.TenantId) other.Flow = null;
                }
        }
    }
}
