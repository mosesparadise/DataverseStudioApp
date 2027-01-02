using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Win32;
using Studio.Dataverse;
using Studio.Identity;

namespace Studio.Desktop;

// Only machine administrators may provide the policy endpoint. Never derive it from a
// pasted link, a browser setting, a project file or a Dataverse response.
internal sealed record ManagedRoute(Uri Origin, Guid Api, Guid Desktop, Guid? Assigned, Guid? Invitation)
{
    internal static ManagedRoute? Resolve(DataverseEnvironment env)
    {
        using var key = DesktopIdentity.AuditRegistration(env);
        if (key == null) return null;
        return Parse(name => key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
    }

    internal static ManagedRoute Parse(Func<string,string?> setting)
    {
        static DesktopError Invalid() => new("This environment requires a valid managed Audit configuration.");
        Guid Id(string name) => Guid.TryParse(setting(name),out var id) && id != Guid.Empty ? id : throw Invalid();
        if (!Uri.TryCreate(setting("Origin"),UriKind.Absolute,out var uri) || uri.Scheme != "https" ||
            uri.HostNameType != UriHostNameType.Dns || !uri.IsDefaultPort || uri.UserInfo != "" ||
            uri.PathAndQuery != "/" || uri.Fragment != "") throw Invalid();
        return new(uri,Id("ApiClientId"),Id("DesktopClientId"),
            setting("AssignedClientId") == null ? null : Id("AssignedClientId"),
            setting("InvitationId") == null ? null : Id("InvitationId"));
    }
}

internal sealed record ManagedGrant(Guid Human,string Token,DateTimeOffset Expires)
{
    public override string ToString() => nameof(ManagedGrant);
}

internal sealed partial class AuditWorkspace
{
    internal TimeProvider Clock { get; init; } = TimeProvider.System;
    internal Func<DataverseEnvironment,ManagedRoute?> Enrollment { get; init; } = ManagedRoute.Resolve;
    internal Func<nint,Guid,Guid,Guid,CancellationToken,Task<ManagedGrant>> Authenticate { get; init; }
        = async (window,tenant,desktop,api,ct) =>
        {
            var result = await AuditPrompt.SignInAsync(window,tenant,desktop,api,ct);
            return new(Guid.Parse(result.UniqueId),result.AccessToken,result.ExpiresOn);
        };
    private sealed record Rule(string Table, string Field, bool Mask);
    private sealed record Policy(Guid UserId, Guid OrganizationId, int Revision, bool ServiceOnly,
        int GraceMinutes, Rule[] Fields, string MicrosoftReveal, string ApplicationReveal, int MaxDays,
        int PageSize, int MaxPages, int SnapshotDays, int NoteDays, string TraceLookup, bool Sharing,
        bool CanDelete, bool Archives, bool CanShare);
    private sealed record Batch(AuditEvent[] Rows,Guid? Next);
    private ManagedRoute? route;
    private Policy? policy;
    private Guid human;
    private string? serviceToken;
    private DateTimeOffset serviceExpiry, lastVerified;
    private bool paused, initialized;
    private bool ServiceOnly => policy?.ServiceOnly == true;
    private bool Assisted => route?.Assigned != null;

    private async Task<bool> AuthorizeAsync(string op,CancellationToken ct)
    {
        var next = Enrollment(Live.Target.Environment);
        if (initialized && next != route)
        {
            Reset();
            throw new DesktopError("Audit enrollment changed. Reconnect before continuing.");
        }
        initialized = true;
        route = next;
        if (route == null) return true;
        if (Live.Application) throw new DesktopError("Connect with your Microsoft account to use managed Audit access.");
        if (serviceToken == null || serviceExpiry <= Clock.GetUtcNow())
        {
            if (op != "state") throw new DesktopError("Return to Audit Explorer to renew your managed access.");
            var result = await Authenticate(owner,Live.Target.Environment.TenantId,route.Desktop,route.Api,ct);
            if (human != Guid.Empty && human != result.Human) throw Invalid();
            serviceToken = result.Token;
            human = result.Human;
            serviceExpiry = result.Expires;
        }
        try
        {
            var fresh = await ManagedAsync<Policy>("policy",new { invitationId = policy == null ? route.Invitation : null },ct);
            if (fresh.OrganizationId != Live.Target.Environment.OrganizationId || fresh.UserId == Guid.Empty ||
                (!Assisted && fresh.UserId != Live.Target.UserId) || Assisted && !fresh.ServiceOnly ||
                fresh.Revision < 1 || fresh.Fields == null || fresh.GraceMinutes is < 0 or > 5 ||
                fresh.MaxPages is < 1 or > 40 || fresh.PageSize is < 1 or > 250 || fresh.MaxDays is < 1 or > 31)
                throw new DesktopError("Managed access does not match this environment or account.");
            paused = false;
            lastVerified = Clock.GetUtcNow();
            var changed = policy != null && (policy.Revision != fresh.Revision || fresh.UserId != policy.UserId ||
                policy.ServiceOnly != fresh.ServiceOnly);
            policy = fresh;
            if (!changed) return true;
            Reset();
            vault = new(1,AuditSettings.Default,[]);
            notice = "Policy changed. Search again under the new permissions.";
            return false;
        }
        catch (HttpRequestException) when (policy is { GraceMinutes: > 0 } &&
            Clock.GetUtcNow() < lastVerified.AddMinutes(policy.GraceMinutes) && op != "verify")
        {
            paused = true;
            ClearSelection();
            sessionConsent = false;
            notice = "Managed access paused. Only previously loaded summaries are available.";
            return false;
        }
        catch
        {
            Reset(); vault = new(1,AuditSettings.Default,[]); policy = null;
            throw;
        }
    }

    private async Task<T> ManagedAsync<T>(string action, object arguments,CancellationToken ct)
    {
        var environment = Live.Target.Environment;
        if (route == null || serviceToken == null || serviceExpiry <= Clock.GetUtcNow()) throw Invalid();
        var request = JsonSerializer.SerializeToElement(arguments,JsonSerializerOptions.Web)
            .EnumerateObject().ToDictionary(p => p.Name,p => (object?)p.Value);
        request.Add("tenantId",environment.TenantId);
        request.Add("protocol",1);
        request.Add("organizationId",environment.OrganizationId);
        request.Add("sessionId",tab.Scope);
        request.Add("revision",action == "policy" ? 0 : policy?.Revision ?? throw Invalid());
        request.Add("clientId",route.Assigned);
        using var message = new HttpRequestMessage(HttpMethod.Post,new Uri(route.Origin,"/api/v1/managed/audit/" + action))
        {
            Content = JsonContent.Create(request)
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer",serviceToken);
        using var response = await http.SendAsync(message,HttpCompletionOption.ResponseHeadersRead,ct);
        if ((int)response.StatusCode >= 500) throw new HttpRequestException();
        if (!response.IsSuccessStatusCode)
            throw new DataverseException("managed_access",(int)response.StatusCode);
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024,ct);
        return await response.Content.ReadFromJsonAsync<T>(ct) ?? throw Invalid();
    }

    private async Task<IReadOnlyList<AuditEvent>> PageAsync(AuditQuery query,CancellationToken ct)
    {
        if (ServiceOnly)
        {
            var page = await ManagedAsync<Batch>("search",new { query, cursor = managedCursor },ct);
            ct.ThrowIfCancellationRequested();
            managedCursor = page.Next;
            return page.Rows;
        }
        var direct = await reader.AuditPageAsync(Live.Target,Live.Token,query,cursor,ct);
        ct.ThrowIfCancellationRequested();
        cursor = direct.Next;
        return direct.Rows;
    }

    private Task<AuditEvent> RefreshAsync(Guid auditId,CancellationToken ct) => ServiceOnly
        ? ManagedAsync<AuditEvent>("byId",new { auditId },ct)
        : reader.AuditByIdAsync(Live.Target,Live.Token,auditId,ct);
}
