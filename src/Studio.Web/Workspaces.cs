using System.Security.Cryptography;
using Studio.Dataverse;

namespace Studio.Web;

internal static class Handles
{
    public static string New() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}

internal interface IDelegation
{
    Identity Account { get; }
    Task<string> AccessAsync(Uri origin, CancellationToken cancellation);
}

internal sealed record BeginRequest(Guid? TenantId = null, Guid? Id = null, string? Intent = null);
internal sealed record CardRequest(Guid Id);
internal sealed record Capabilities(bool Classify, bool Detail);
internal sealed record Card(Guid Id, Guid TenantId, Guid OrganizationId, string Name, string Url,
    string Account, string? Capture, string? Scope, Capabilities? Capabilities, string Kind = "unknown",
    string Method = "microsoft", Guid? ClientId = null, Guid? CredentialId = null, Guid? CorrelationId = null)
{
    public bool TraceAccess { get; init; } = true;
    public static Card For(Guid id, DataverseEnvironment target, Identity account, string? capture = null,
        string? scope = null, Capabilities? capabilities = null) => new(id, target.TenantId, target.OrganizationId,
        target.Name, target.ResourceOrigin.GetLeftPart(UriPartial.Authority), account.Name, capture, scope, capabilities);
}

internal sealed class BrowserSession(DateTimeOffset expires)
{
    public DateTimeOffset Expires => Owner == null && AnonymousUntil.HasValue ? AnonymousUntil.Value : expires;
    public DateTimeOffset? AnonymousUntil { get; set; }
    public System.Net.IPAddress? AnonymousSource { get; init; }
    public string Id { get; set; } = Handles.New();
    public string Csrf { get; set; } = Handles.New();
    public Identity? Owner { get; set; }
    public Dictionary<Guid, Workspace> Tabs { get; } = [];
    public void Revoke()
    {
        foreach (var tab in Tabs.Values) tab.Close();
        Tabs.Clear();
    }
}

internal sealed class Workspace(BrowserSession browser, Guid id)
{
    public BrowserSession Browser { get; } = browser;
    public DateTimeOffset LastUsed { get; set; }
    public Guid Id { get; } = id;
    public Identity Owner => Browser.Owner ?? throw StudioError.SignIn();
    public SignInFlow? Flow { get; set; }
    public PendingApplication? Application { get; set; }
    public SavedCard? Interrupted { get; set; }
    public ActiveScope? Active { get; set; }
    public string? Error { get; set; }

    public void CancelPending()
    {
        Flow = null;
        var candidate = Application;
        Application = null;
        candidate?.Dispose();
    }

    public void Close(bool interrupted = false)
    {
        CancelPending();
        var prior = Active;
        Active = null;
        Interrupted = interrupted ? prior?.Hint : null;
        prior?.Revoked.Cancel();
        (prior?.Delegation as IDisposable)?.Dispose();
    }
}

internal sealed class SignInFlow(Workspace tab, DateTimeOffset expires, Guid? tenantId, SavedCard? card,
    Identity? expected, Guid? expectedUser)
{
    public Workspace Tab { get; } = tab;
    public DateTimeOffset Expires { get; } = expires;
    public Guid? TenantId { get; } = tenantId;
    public SavedCard? Pinned { get; } = card;
    public Identity? Expected { get; } = expected;
    public Guid? ExpectedUser { get; } = expectedUser;
    public string Scheme => TenantId == null ? "Owner" : "Connector";
    public string Authority => "https://login.microsoftonline.com/" + (TenantId?.ToString("D") ?? "organizations");
    public string Ticket { get; } = Handles.New();
    public bool Challenged { get; set; }
    public bool Redeemed { get; set; }
    public IDelegation? Delegation { get; set; }
    public Dictionary<Guid, DataverseEnvironment> Choices { get; set; } = [];
    public Guid Verification { get; set; }
    public Receipt? Receipt { get; set; }
}

internal sealed record Receipt(Guid Id, VerifiedEnvironment Verified, SavedCard? Prior, DateTimeOffset Expires);
internal sealed record Snapshot(string Id, Dictionary<Guid, Guid?> Rows, DateTimeOffset Expires);
internal sealed class ActiveScope(Guid cardId, IDelegation delegation, VerifiedEnvironment verified, AppBinding? application = null)
{
    public string Handle { get; } = Handles.New();
    public Guid CardId { get; } = cardId;
    public IDelegation Delegation { get; } = delegation;
    public VerifiedEnvironment Verified { get; } = verified;
    public AppBinding? Application { get; } = application;
    public SavedCard Hint => new(CardId, Verified.Environment, Application?.Identity ?? Delegation.Account,
        Verified.UserId, Guid.Empty, Application?.Method ?? "microsoft", Application?.CredentialId);
    public CancellationTokenSource Revoked { get; } = new();
    public Snapshot? Snapshot { get; set; }
    public long LatestOpen { get; set; }
}
