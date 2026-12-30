using Studio.Dataverse;

namespace Studio.Web;

internal sealed record AdminRequest(Guid TenantId, Guid OrganizationId);
internal sealed record ChangeRequest(Guid TenantId, Guid OrganizationId, ApplicationChange Change);

internal sealed partial class StudioSessions
{
    private async Task<bool> AdministratorAsync(ActiveScope human, CancellationToken ct)
    {
        if (human.Application != null) throw Denied();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, human.Revoked.Token);
        var token = await human.Delegation.AccessAsync(human.Verified.Environment.ResourceOrigin, linked.Token);
        return await dataverse.IsAdministratorAsync(human.Verified, token, linked.Token);
    }

    public async Task<object> ManageAsync(Workspace tab, Guid tenant, Guid org, ApplicationChange? change,
        CancellationToken ct)
    {
        ActiveScope? human;
        lock (gate)
        {
            Check(tab);
            if (tenant == Guid.Empty || org == Guid.Empty || !Enabled(tab.Owner)) throw Denied();
            human = tab.Active is { Application: null } active && active.Verified.Environment.TenantId == tenant &&
                active.Verified.Environment.OrganizationId == org ? active : null;
        }
        var admin = human != null && await AdministratorAsync(human, ct);
        lock (gate)
        {
            Check(tab);
            ct.ThrowIfCancellationRequested();
            if (!Enabled(tab.Owner)) throw Denied();
            if (human != null && human != tab.Active) throw StudioError.Changed();
            if (change != null)
            {
                Store.Change(tab.Owner, tenant, org, admin, change);
                RefreshAccess();
            }
            // An access manager may have no personal connection. Store always checks the
            // current owner, application and manager ceiling, including on every mutation.
            var result = Store.Describe(tab.Owner, tenant, org, admin);
            return new
            {
                result.Administrator, result.AssignedOnly, result.Revision,
                applications = result.Applications.Select(Option).ToArray(), result.Grants
            };
        }
    }

    public async Task ForgetApplicationAsync(Workspace tab, Guid id, CancellationToken ct)
    {
        Identity owner;
        lock (gate) { Check(tab); owner = tab.Owner; }
        await Store.ForgetAsync(owner, id, ct);
        lock (gate)
        {
            foreach (var card in cards.Read(owner).Where(c => c.CredentialId == id && c.Method == "direct"))
                cards.Save(owner, card.Account, new(card.Target, card.UserId, "unknown"), card, card.Method);
            RefreshAccess();
            foreach (var browser in sessions.Values.Where(b => b.Owner?.Key == owner.Key))
                foreach (var other in browser.Tabs.Values)
                    if (other.Interrupted?.CredentialId == id)
                        other.Interrupted = other.Interrupted with { CredentialId = null };
        }
    }
}
