using Studio.Dataverse;

namespace Studio.Web;

internal sealed partial class StudioSessions
{
    private static void Match(DataverseEnvironment expected, DataverseEnvironment actual)
    {
        if (expected.OrganizationId != actual.OrganizationId || expected.TenantId != actual.TenantId ||
            expected.ResourceOrigin != actual.ResourceOrigin || expected.ApiOrigin != actual.ApiOrigin ||
            !string.Equals(expected.EnvironmentId, actual.EnvironmentId, StringComparison.OrdinalIgnoreCase))
            throw StudioError.Changed();
    }

    private void Current(Workspace tab, PendingApplication candidate)
    {
        Check(tab);
        if (tab.Application != candidate || candidate.Shared && tab.Active != candidate.Administrator)
            throw StudioError.Changed();
    }

    private void ValidateReview(Workspace tab, PendingApplication candidate)
    {
        Current(tab, candidate);
        var target = candidate.Receipt!.Verified.Environment;
        var binding = candidate.Binding!;
        if (!Permitted(tab.Owner, binding.Method, binding.Kind, target)) throw Denied();
        var revision = candidate.Shared
            ? Store.Describe(tab.Owner, target.TenantId, target.OrganizationId, true).Revision
            : Access(tab.Owner, target, binding).Revision;
        if (revision != candidate.Revision) throw StudioError.Changed();
    }

    public async Task<Card> VerifyApplicationAsync(Workspace tab, ApplicationRequest request, CancellationToken ct)
    {
        var candidate = new PendingApplication(Now.AddMinutes(2), request.Shared);
        IDelegation? signer = null;
        ApplicationCredential? material = null;
        try
        {
            SavedCard? saved;
            SavedCard? expected;
            ApplicationListing? option;
            lock (gate)
            {
                Check(tab);
                if (tokens == null || !settings.Configured || !Enabled(tab.Owner)) throw Denied();
                if (request.Id == null ? request.Intent != null : request.Intent is not ("switch" or "open" or "reconnect"))
                    throw StudioError.Invalid();
                if (request.Shared != request.Revision.HasValue || request.Shared && request.Remember)
                    throw StudioError.Invalid();
                if ((request.Shared || request.Remember) && !Store.StorageAvailable)
                    throw new StudioError(503, "application_vault", "Protected storage is unavailable. Try session-only access.");
                saved = request.Id.HasValue ? cards.Get(tab.Owner, request.Id.Value) : null;
                expected = saved == null || request.Intent == "switch" || request.Shared ? null : Preferred(tab, saved);
                option = request.OptionId is Guid id
                    ? Store.List(tab.Owner).SingleOrDefault(a => a.Id == id) ?? throw Denied() : null;
                if (option != null && (request.Shared || request.Remember || request.Credential != null ||
                    request.ClientId != null || request.TenantId != null || request.Url != null || request.Label != null))
                    throw StudioError.Invalid();
                if (request.Shared)
                {
                    if (saved == null || tab.Active is not { Application: null } human || human.CardId != saved.Id)
                        throw Denied();
                    candidate.Administrator = human;
                }
                tab.CancelPending();
                tab.Error = null;
                candidate.Tenant = option?.Target.TenantId ?? request.TenantId;
                candidate.Origin = option?.Target.ResourceOrigin ??
                    DataverseTransport.ValidateOrigin(request.Url ?? throw StudioError.Invalid());
                tab.Application = candidate;
            }

            var tenant = option?.Target.TenantId ?? request.TenantId ?? throw StudioError.Invalid();
            var client = option?.ClientId ?? request.ClientId ?? throw StudioError.Invalid();
            var origin = candidate.Origin;
            var label = option?.Name ?? request.Label?.Trim();
            if (tenant == Guid.Empty || tenant == StudioAuth.Personal || client == Guid.Empty ||
                client == settings.Owner?.ClientId || client == settings.Connector?.ClientId ||
                string.IsNullOrEmpty(label) || label.Length > 100 || label.Any(char.IsControl)) throw StudioError.Invalid();
            var method = option?.Shared == true || request.Shared ? "assigned" : "direct";
            if (!Permitted(tab.Owner, method, option?.Kind ?? request.Credential?.Kind ?? throw StudioError.Invalid(),
                option?.Target ?? saved?.Target)) throw Denied();
            if (saved != null && (saved.Target.TenantId != tenant || saved.Target.ResourceOrigin != origin) ||
                expected != null && (expected.Method != method || expected.Account.ObjectId != client ||
                    expected.CredentialId != option?.Id)) throw StudioError.Changed();

            if (candidate.Administrator is { } admin)
            {
                if (!await AdministratorAsync(admin, ct)) throw Denied();
                lock (gate)
                {
                    Current(tab, candidate);
                    var target = admin.Verified.Environment;
                    var management = Store.Describe(tab.Owner, tenant, target.OrganizationId, true);
                    if (management.Revision != request.Revision) throw StudioError.Changed();
                    candidate.Replacing = management.Applications.Any(a => a.ClientId == client);
                }
            }

            material = option == null
                ? ApplicationTokens.Prepare(request.Credential ?? throw StudioError.Invalid())
                : await Store.ResolveAsync(tab.Owner, option.Id, ct);
            var binding = new AppBinding(new(tenant, client, label), method, option?.Id, option?.Revision ?? 0,
                "Metadata", material.Kind);
            lock (gate)
            {
                Current(tab, candidate);
                if (option != null) Access(tab.Owner, option.Target, binding);
                if (!request.Shared && saved != null) Access(tab.Owner, saved.Target, binding);
            }
            signer = tokens.Create(tab.Owner, tenant, client, origin, material, method == "assigned");
            if (signer.Account.TenantId != tenant || signer.Account.ObjectId != client) throw Denied();
            var token = await signer.AccessAsync(origin, ct);
            var verified = await dataverse.IdentifyApplicationAsync(tenant, origin, token, ct);
            var environment = verified.Environment;
            if (saved != null) Match(saved.Target, environment);
            if (option != null) Match(option.Target, environment);
            if (expected != null && expected.UserId != verified.UserId ||
                option != null && option.UserId != verified.UserId) throw StudioError.Changed();

            SavedCard? prior;
            lock (gate)
            {
                Current(tab, candidate);
                if (!Permitted(tab.Owner, method, binding.Kind, environment)) throw Denied();
                prior = cards.Read(tab.Owner).SingleOrDefault(c => c.Target.TenantId == tenant &&
                    c.Target.OrganizationId == environment.OrganizationId);
                if (prior != null && !prior.Matches(environment) || saved != null && saved.Revision != prior?.Revision)
                    throw StudioError.Changed();
                if (request.Shared) candidate.Revision = request.Revision!.Value;
                else
                {
                    var access = Access(tab.Owner, environment, binding);
                    binding = binding with { Level = access.Level };
                    binding = binding with { Approved = Effective(environment, binding) };
                    candidate.Revision = access.Revision;
                    candidate.Replacing = request.Remember && Store.Personal(tab.Owner).Any(a =>
                        a.ClientId == client && a.Target.TenantId == tenant &&
                        a.Target.OrganizationId == environment.OrganizationId);
                }
                candidate.Binding = binding;
            }

            // No trace probe before the target, caller and access policy agree.
            var probe = await dataverse.VerifyAsync(environment, token, false, ct);
            if (probe != verified) throw StudioError.Changed();
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                Current(tab, candidate);
                candidate.Expires = Now.AddMinutes(2);
                candidate.Receipt = new(Guid.NewGuid(), verified, prior, candidate.Expires);
                ValidateReview(tab, candidate);
                Store.AuditDecision(tab.Owner, environment, client, "verify", candidate.Revision, true);
                candidate.Signer = signer;
                signer = null;
                if (request.Shared || request.Remember)
                {
                    candidate.Save = material;
                    material = null;
                }
                return Review(candidate);
            }
        }
        catch
        {
            lock (gate) if (tab.Application == candidate) tab.CancelPending();
            throw;
        }
        finally
        {
            (signer as IDisposable)?.Dispose();
            material?.ClearBytes();
            request.Credential?.ClearBytes();
        }
    }

    public async Task OpenApplicationAsync(Workspace tab, Guid confirmation, bool shared, CancellationToken ct)
    {
        PendingApplication candidate;
        AppBinding binding;
        Receipt receipt;
        IDelegation signer;
        lock (gate)
        {
            Check(tab);
            candidate = tab.Application ?? throw StudioError.Changed();
            receipt = candidate.Receipt ?? throw StudioError.Changed();
            if (candidate.Shared != shared || receipt.Id != confirmation || candidate.Opening) throw StudioError.Changed();
            ValidateReview(tab, candidate);
            candidate.Opening = true;
            signer = candidate.Signer!;
            binding = candidate.Binding!;
        }
        try
        {
            var target = receipt.Verified.Environment;
            var token = await signer.AccessAsync(target.ResourceOrigin, ct);
            var identified = await dataverse.IdentifyApplicationAsync(target.TenantId, target.ResourceOrigin, token, ct);
            if (identified != receipt.Verified) throw StudioError.Changed();
            lock (gate) ValidateReview(tab, candidate);
            if (await dataverse.VerifyAsync(target, token, false, ct) != receipt.Verified) throw StudioError.Changed();
            ApplicationCredential? save;
            lock (gate)
            {
                ValidateReview(tab, candidate);
                save = candidate.Save;
            }
            await using var stage = save == null ? null : await Store.StageAsync(tab.Owner, identified,
                binding.Identity.ObjectId, binding.Identity.Name, save, shared, candidate.Revision, ct);
            if (shared && !await AdministratorAsync(candidate.Administrator!, ct)) throw Denied();
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                ValidateReview(tab, candidate);
                if (shared)
                {
                    if (cards.Get(tab.Owner, candidate.Administrator!.CardId).Revision != receipt.Prior?.Revision)
                        throw StudioError.Changed();
                    Store.Commit(stage!);
                    tab.CancelPending();
                }
                else
                {
                    if (stage != null) binding = binding with { CredentialId = stage.Listing.Id, Version = stage.Revision };
                    var card = cards.Save(tab.Owner, binding.Identity, identified, receipt.Prior, binding.Method, binding.CredentialId);
                    try
                    {
                        Store.AuditDecision(tab.Owner, target, binding.Identity.ObjectId, "open", candidate.Revision, true);
                        if (stage != null) Store.Commit(stage);
                    }
                    catch { cards.Restore(tab.Owner, card, receipt.Prior); throw; }
                    candidate.Signer = null; // ownership moves to the new tab scope
                    tab.Close();
                    tab.Active = new(card.Id, signer, identified, binding);
                }
                if (stage != null) RefreshAccess();
            }
        }
        catch
        {
            lock (gate) if (tab.Application == candidate) tab.CancelPending();
            throw;
        }
    }
}
