using Studio.Dataverse;

namespace Studio.Web;

internal sealed partial class StudioSessions
{
    private async Task<VerifiedEnvironment> VerifyBrowserAsync(DataverseEnvironment target, Identity actor,
        string token, CancellationToken ct)
    {
        try
        {
            return await dataverse.VerifyAsync(target, token, config.GetValue<bool>($"Studio:Capture:{target.TenantId:D}"), ct);
        }
        catch (DataverseException ex) when (ex.StatusCode == 403 && audits != null)
        {
            // A delegated policy manager needs no trace or audit data rights to administer masking.
            var scope = await CheckAuditCallerAsync(target, null, token, ct);
            var admin = await dataverse.IsAdministratorAsync(scope, token, ct);
            audits.Administer(target, actor, admin, new("describe", 0, Guid.Empty));
            return scope with { TraceAccess = false };
        }
    }

    public async Task DiscoverAsync(SignInFlow flow, IDelegation delegation, CancellationToken ct)
    {
        lock (gate)
        {
            Check(flow);
            if (flow.TenantId != delegation.Account.TenantId || !flow.Redeemed || flow.Delegation != null)
                throw StudioError.Changed();
            if (flow.Expected != null && flow.Expected.Key != delegation.Account.Key)
                throw new StudioError(409, "account_mismatch", "Use the saved account or choose Switch account.");
        }
        var token = await delegation.AccessAsync(StudioAuth.Discovery, ct);
        var found = await dataverse.DiscoverAsync(delegation.Account.TenantId, token, ct);
        if (flow.Pinned != null)
        {
            found = found.Where(flow.Pinned.Matches).ToList();
            if (found.Count != 1)
                throw new StudioError(409, "target_changed", "The saved organization or its address could not be verified.");
        }
        lock (gate)
        {
            Check(flow);
            flow.Choices = found.ToDictionary(_ => Guid.NewGuid());
            flow.Delegation = delegation;
        }
    }

    public async Task<Card> VerifyAsync(Workspace tab, Guid choice, CancellationToken ct)
    {
        SignInFlow flow;
        DataverseEnvironment target;
        IDelegation delegation;
        var attempt = Guid.NewGuid();
        lock (gate)
        {
            Check(tab);
            flow = tab.Flow ?? throw StudioError.Changed();
            delegation = flow.Delegation ?? throw StudioError.Changed();
            target = flow.Choices.GetValueOrDefault(choice) ?? throw StudioError.Changed();
            flow.Receipt = null;
            flow.Verification = attempt;
        }
        var token = await delegation.AccessAsync(target.ResourceOrigin, ct);
        var verified = await VerifyBrowserAsync(target, delegation.Account, token, ct);
        lock (gate)
        {
            Check(flow);
            if (flow.Verification != attempt || flow.ExpectedUser != null && verified.UserId != flow.ExpectedUser)
                throw StudioError.Changed();
            var prior = cards.Read(tab.Owner).SingleOrDefault(card => card.Target.TenantId == target.TenantId &&
                card.Target.OrganizationId == target.OrganizationId);
            if (prior != null && !prior.Matches(target) || flow.Pinned != null && prior?.Revision != flow.Pinned.Revision)
                throw StudioError.Changed();
            flow.Receipt = new(Guid.NewGuid(), verified, prior, Now.AddMinutes(2));
            return Card.For(flow.Receipt.Id, target, delegation.Account, verified.Capture) with { TraceAccess = verified.TraceAccess };
        }
    }

    public async Task ActivateAsync(Workspace tab, Guid confirmation, CancellationToken ct)
    {
        bool application;
        lock (gate) application = tab.Application != null;
        if (application)
        {
            await OpenApplicationAsync(tab, confirmation, false, ct);
            return;
        }
        SignInFlow flow;
        Receipt receipt;
        IDelegation delegation;
        lock (gate)
        {
            Check(tab);
            flow = tab.Flow ?? throw StudioError.Changed();
            receipt = flow.Receipt ?? throw StudioError.Changed();
            if (receipt.Id != confirmation) throw StudioError.Changed();
            delegation = flow.Delegation ?? throw StudioError.Changed();
        }
        var target = receipt.Verified.Environment;
        var token = await delegation.AccessAsync(target.ResourceOrigin, ct);
        var verified = await VerifyBrowserAsync(target, delegation.Account, token, ct);
        lock (gate)
        {
            Check(flow);
            if (flow.Receipt != receipt || verified != receipt.Verified) throw StudioError.Changed();
            var card = cards.Save(tab.Owner, delegation.Account, verified, receipt.Prior);
            tab.Close();
            tab.Active = new(card.Id, delegation, verified);
        }
    }
}
