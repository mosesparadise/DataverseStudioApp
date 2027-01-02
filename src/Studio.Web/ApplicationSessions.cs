using Studio.Dataverse;

namespace Studio.Web;

internal sealed record ApplicationRequest(Guid? TenantId = null, string? Url = null, Guid? ClientId = null,
    string? Label = null, ApplicationCredential? Credential = null, bool Remember = false, bool Shared = false,
    Guid? OptionId = null, Guid? Id = null, string? Intent = null, long? Revision = null);

internal sealed record AppBinding(Identity Identity, string Method, Guid? CredentialId, long Version,
    string Level, string Kind, Capabilities? Approved = null);

internal sealed class PendingApplication(DateTimeOffset expires, bool shared) : IDisposable
{
    public DateTimeOffset Expires { get; set; } = expires;
    public bool Shared { get; } = shared;
    public bool Replacing { get; set; }
    public Guid? Tenant { get; set; }
    public Uri? Origin { get; set; }
    public long Revision { get; set; }
    public Receipt? Receipt { get; set; }
    public AppBinding? Binding { get; set; }
    public ActiveScope? Administrator { get; set; }
    public IDelegation? Signer { get; set; }
    public ApplicationCredential? Save { get; set; }
    public bool Opening { get; set; }

    public void Dispose()
    {
        (Signer as IDisposable)?.Dispose();
        Signer = null;
        Save?.ClearBytes();
        Save = null;
    }
}

internal sealed partial class StudioSessions
{
    private static StudioError Denied() => new(403, "application_forbidden",
        "This application is unavailable. Check the assignment and environment policy.");
    private ApplicationStore Store => applications ?? throw Denied();

    private bool Flag(string path, bool fallback = true) =>
        config[$"Studio:Applications:{path}"] is not string value ? fallback : bool.TryParse(value, out var on) && on;

    private bool Enabled(Identity owner) => applications != null && Flag("Enabled") &&
        (config["Studio:Applications:PilotOnly"] is null ||
         string.Equals(config["Studio:Applications:PilotOnly"], "false", StringComparison.OrdinalIgnoreCase) ||
         Flag($"Pilot:{owner.TenantId:D}:{owner.ObjectId:D}", false));

    private bool KindEnabled(string kind) => Flag($"Credentials:{kind}") && kind switch
    {
        "secret" or "pfx" => true,
        "installed" => Installed,
        "vault" => Vault,
        _ => false
    };

    private bool Permitted(Identity owner, string method, string kind, DataverseEnvironment? target = null) =>
        Enabled(owner) && Flag($"Methods:{method}") && KindEnabled(kind) &&
        (target == null || Flag($"Environments:{target.TenantId:D}:{target.OrganizationId:D}"));

    public void RequireApplicationSetup(Workspace tab)
    {
        lock (gate)
        {
            Check(tab);
            if (!Enabled(tab.Owner)) throw Denied();
        }
    }

    private bool Installed => host?.IsDevelopment() == true && new Uri(settings.Origin).IsLoopback &&
        config.GetValue<bool>("Studio:EnableInstalledCertificates");
    private bool Vault => config.GetSection("Studio:ApplicationSigners").GetChildren().Any(s => s["Kind"] == "vault");

    private static object TargetInfo(DataverseEnvironment target) => new
    {
        target.TenantId, target.OrganizationId, target.Name, url = target.ResourceOrigin.GetLeftPart(UriPartial.Authority)
    };

    private static object Option(ApplicationListing item) => new
    {
        item.Id, item.Target.TenantId, item.Target.OrganizationId, item.Target.Name,
        url = item.Target.ResourceOrigin.GetLeftPart(UriPartial.Authority),
        item.ClientId, label = item.Name, item.Kind, item.Shared
    };

    private object? Options(Identity? owner)
    {
        if (owner == null || !Enabled(owner)) return null;
        try
        {
            return new
            {
                enabled = true, installed = KindEnabled("installed"), vault = KindEnabled("vault"),
                secret = KindEnabled("secret"), pfx = KindEnabled("pfx"),
                direct = Flag("Methods:direct"), assigned = Flag("Methods:assigned"),
                remember = Store.StorageAvailable,
                options = Store.List(owner).Where(a => Permitted(owner, a.Shared ? "assigned" : "direct",
                    a.Kind, a.Target)).Select(Option).ToArray(),
                personal = Store.Personal(owner).Select(Option).ToArray(),
                managed = Store.Managed(owner).Select(TargetInfo).ToArray()
            };
        }
        catch (StudioError error) when (error.Status == 503)
        {
            return new { enabled = false, unavailable = true, installed = false, vault = false, remember = false,
                options = Array.Empty<object>(), managed = Array.Empty<object>() };
        }
    }

    private static SavedCard Preferred(Workspace tab, SavedCard saved) =>
        tab.Active?.CardId == saved.Id ? tab.Active.Hint :
        tab.Interrupted?.Id == saved.Id ? tab.Interrupted : saved;

    private static Card Summary(SavedCard saved) => Card.For(saved.Id, saved.Target, saved.Account) with
    {
        Method = saved.Method, ClientId = saved.Method == "microsoft" ? null : saved.Account.ObjectId,
        CredentialId = saved.CredentialId
    };

    private Capabilities Effective(DataverseEnvironment target, AppBinding? binding)
    {
        var max = Grants(target);
        return binding == null ? max :
            new(max.Classify && binding.Level is "Classify" or "Detail", max.Detail && binding.Level == "Detail");
    }

    private Card ActiveCard(ActiveScope active)
    {
        var target = active.Verified.Environment;
        var ids = active.Snapshot?.Rows.Values.Distinct().Take(2).ToArray();
        return Summary(active.Hint) with
        {
            Capture = active.Verified.Capture, Scope = active.Handle,
            TraceAccess = active.Verified.TraceAccess,
            Capabilities = Effective(target, active.Application), CorrelationId = ids is [Guid id] ? id : null
        };
    }

    private Card Review(PendingApplication pending)
    {
        var receipt = pending.Receipt!;
        var binding = pending.Binding!;
        var verified = receipt.Verified;
        return Card.For(receipt.Id, verified.Environment, binding.Identity, verified.Capture,
            capabilities: pending.Shared ? new(false, false) : Effective(verified.Environment, binding)) with
        {
            Method = binding.Method, ClientId = binding.Identity.ObjectId, CredentialId = binding.CredentialId
        };
    }

    private object? Pending(Workspace tab)
    {
        if (tab.Application is { Receipt: not null } candidate)
        {
            var card = Review(candidate);
            return new
            {
                card.TenantId, card.Account, choices = Array.Empty<Card>(), verified = card,
                candidate.Shared, candidate.Replacing, remember = candidate.Save != null,
                credentialKind = candidate.Binding!.Kind
            };
        }
        var flow = tab.Flow;
        if (flow?.Delegation == null) return null;
        var account = flow.Delegation.Account;
        return new
        {
            flow.TenantId, account = account.Name,
            choices = flow.Choices.Select(c => Card.For(c.Key, c.Value, account)).ToArray(),
            verified = flow.Receipt is { } r ? Card.For(r.Id, r.Verified.Environment, account,
                r.Verified.Capture, capabilities: Grants(r.Verified.Environment)) with { TraceAccess = r.Verified.TraceAccess } : null
        };
    }

    private ApplicationAccess Access(Identity owner, DataverseEnvironment target, AppBinding binding)
    {
        if (!Permitted(owner, binding.Method, binding.Kind, target)) throw Denied();
        var access = Store.Check(owner, target.TenantId, target.OrganizationId, binding.Identity.ObjectId,
            binding.Method == "assigned");
        if (!access.Allowed || binding.CredentialId is Guid id && !Store.IsCurrent(owner, id, binding.Version))
        {
            Store.AuditDecision(owner, target, binding.Identity.ObjectId, "verify", access.Revision, false);
            throw Denied();
        }
        if (binding.Approved != null && binding.Approved != Effective(target, binding)) throw Denied();
        return access;
    }

    // Recheck before and after each read, on session refresh and immediately on a local policy mutation.
    private void Recheck(Workspace tab)
    {
        if (tab.Active is { Application: { } binding } active)
        {
            try
            {
                if (Access(tab.Owner, active.Verified.Environment, binding).Level != binding.Level) throw Denied();
            }
            catch (StudioError)
            {
                tab.Close(interrupted: true);
                tab.Error = "Application access changed. Reconnect to verify your access.";
            }
        }
        if (tab.Application is { Receipt: not null } pending)
        {
            try { ValidateReview(tab, pending); }
            catch (StudioError) { tab.CancelPending(); tab.Error = "Application access changed. Verify again."; }
        }
    }

    private void RefreshAccess()
    {
        foreach (var browser in sessions.Values)
            foreach (var tab in browser.Tabs.Values)
                Recheck(tab);
    }
}
