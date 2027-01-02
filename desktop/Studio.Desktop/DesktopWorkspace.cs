using Studio.Identity;

namespace Studio.Desktop;

internal sealed class DesktopError(string message) : Exception(message);

internal sealed class DesktopWorkspace(LiveAccess access, string level) : IDisposable
{
    private readonly CancellationTokenSource revoked = new();
    internal LiveAccess Live { get; } = access;
    internal bool AuditEnabled { get; init; } = DesktopIdentity.AuditEnabled;
    internal bool Unmasked => Live.Target.TraceAccess && level == "Unmasked";
    private bool CanReadDetails => Live.Target.TraceAccess && (level == "Detail" || Unmasked);
    private bool CanClassify => Live.Target.TraceAccess && (level == "Classify" || CanReadDetails);
    internal Guid Scope { get; } = Guid.NewGuid();
    internal CancellationToken Cancellation => revoked.Token;
    internal sealed record Selection(Guid Id, DateTimeOffset Until, Dictionary<Guid, Guid?> Rows);
    internal Selection? Snapshot;
    internal long Revision;
    internal AuditWorkspace? Audit;

    internal object Display()
    {
        var env = Live.Target.Environment;
        return new
        {
            id = env.OrganizationId, tenantId = env.TenantId, organizationId = env.OrganizationId,
            name = env.Name, tenantLabel = env.Name, url = env.ResourceOrigin.GetLeftPart(UriPartial.Authority),
            account = Live.Account, scope = Scope, live = true, method = Live.Application ? "direct" : "microsoft",
            kind = "unknown", capture = Live.Target.Capture,
            capabilities = new { trace = Live.Target.TraceAccess, audit = AuditEnabled,
                classify = CanClassify, detail = CanReadDetails, unmasked = Unmasked }
        };
    }

    internal void CheckScope(Guid scope)
    {
        if (Scope != scope || revoked.IsCancellationRequested || Live.Expires <= DateTimeOffset.UtcNow)
            throw new DesktopError("This workspace changed or expired. Review the connection.");
    }

    internal void CheckAccess(Guid scope, bool classify = false, bool detail = false)
    {
        CheckScope(scope);
        if (!Live.Target.TraceAccess || classify && !CanClassify || detail && !CanReadDetails)
            throw new DesktopError("The current trace access setting does not allow this request.");
    }

    public void Dispose()
    {
        revoked.Cancel();
        revoked.Dispose();
        Snapshot = null;
    }
}
