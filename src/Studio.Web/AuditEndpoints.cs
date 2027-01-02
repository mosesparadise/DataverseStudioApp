using Studio.Dataverse;

namespace Studio.Web;

internal sealed record AuditAdminRequest(Guid TenantId, Guid OrganizationId, AuditCommand Command);

internal static class AuditEndpoints
{
    public static void MapAudit(this WebApplication app, RouteGroupBuilder browser)
    {
        // Portal reads and changes all require the existing tab, origin and CSRF checks.
        browser.MapPost("/audit/admin", async (HttpContext context, StudioSessions sessions, AuditStore store) =>
        {
            var request = await context.Request.ReadFromJsonAsync<AuditAdminRequest>(context.RequestAborted)
                ?? throw StudioError.Invalid();
            return await sessions.AuditAdminAsync((Workspace)context.Items[typeof(Workspace)]!,
                context.Request.Headers["X-Studio-Scope"].ToString(), store, request, context.RequestAborted);
        });

        // No browser cookie, CSRF token or managed app credential can stand in for a desktop human.
        var api = app.MapGroup("/api/v1/managed/audit");
        foreach (var action in new[] { "policy", "search", "byId", "metadata", "current", "detail", "cases" })
            api.MapPost("/" + action, async (HttpContext context) =>
            {
                var token = AuditBearer.Token(context);
                if (!context.Request.HasJsonContentType()) throw StudioError.Invalid();
                var request = await context.Request.ReadFromJsonAsync<ManagedRequest>(context.RequestAborted)
                    ?? throw StudioError.Invalid();
                var service = context.RequestServices.GetRequiredService<ManagedAudit>();
                try { return await service.ExecuteAsync(token, action, request, context.RequestAborted); }
                catch (DataverseException ex) when (ex.StatusCode == 403) { throw AuditStore.Forbidden(); }
            });
    }
}

internal sealed partial class StudioSessions
{
    public async Task<AuditAdminState> AuditAdminAsync(Workspace tab, string handle, AuditStore store,
        AuditAdminRequest request, CancellationToken ct)
    {
        ActiveScope human;
        lock (gate)
        {
            Check(tab);
            if (tab.Active is not { Application: null } active || active.Handle != handle ||
                active.Verified.Environment.OrganizationId != request.OrganizationId ||
                active.Verified.Environment.TenantId != request.TenantId ||
                active.Delegation.Account.TenantId != request.TenantId) throw AuditStore.Forbidden();
            human = active;
        }
        var admin = await AdministratorAsync(human, ct);
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            Check(tab);
            if (human != tab.Active || human.Revoked.IsCancellationRequested) throw StudioError.Changed();
            return store.Administer(human.Verified.Environment, human.Delegation.Account, admin,
                request.Command ?? throw StudioError.Invalid());
        }
    }

    internal sealed record AuditAssignment(ApplicationListing App, long Revision);

    // Reuse all Feature 005 pilot, signer, credential rotation and assignment checks, including on rechecks.
    public AuditAssignment Assigned(Identity human, DataverseEnvironment expected, Guid clientId)
    {
        if (tokens == null || !Enabled(human)) throw Denied();
        var option = Store.List(human).SingleOrDefault(item => item.Shared && item.ClientId == clientId &&
            item.Target.TenantId == expected.TenantId && item.Target.OrganizationId == expected.OrganizationId) ?? throw Denied();
        Match(expected, option.Target);
        var access = Access(human, expected, new(new(expected.TenantId, clientId, option.Name), "assigned",
            option.Id, option.Revision, "Metadata", option.Kind));
        return new(option, access.Revision);
    }

    public async Task<string> AssignedTokenAsync(Identity human, AuditAssignment assignment, CancellationToken ct)
    {
        var app = assignment.App;
        var material = await Store.ResolveAsync(human, app.Id, ct);
        IDelegation? signer = null;
        try
        {
            if (assignment != Assigned(human, app.Target, app.ClientId)) throw AuditStore.Stale();
            signer = tokens!.Create(human, app.Target.TenantId, app.ClientId, app.Target.ResourceOrigin, material, true);
            if (signer.Account.TenantId != app.Target.TenantId || signer.Account.ObjectId != app.ClientId) throw Denied();
            return await signer.AccessAsync(app.Target.ResourceOrigin, ct);
        }
        finally
        {
            material.ClearBytes();
            (signer as IDisposable)?.Dispose();
        }
    }

    public async Task<VerifiedEnvironment> CheckAuditCallerAsync(DataverseEnvironment expected, Guid? expectedUser,
        string token, CancellationToken ct)
    {
        var verified = await dataverse.IdentifyApplicationAsync(expected.TenantId, expected.ResourceOrigin, token, ct);
        Match(expected, verified.Environment);
        if (expectedUser != null && expectedUser != verified.UserId) throw Denied();
        return verified;
    }
}
