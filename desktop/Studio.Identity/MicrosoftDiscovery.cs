using System.Security.Cryptography;
using Microsoft.Identity.Client;
using Studio.Dataverse;

namespace Studio.Identity;

// This object lives only between native selection and Dataverse verification.
// It is never an IPC response or a saved environment.
internal sealed record DiscoveredConnection(DesktopProfile Profile, IAccount Account,
    bool RememberEnvironment, bool RememberSignIn, byte[]? Seed) : IDisposable
{
    public void Dispose()
    {
        if (Seed != null) CryptographicOperations.ZeroMemory(Seed);
    }

    public override string ToString() => "Selected Dataverse environment";
}

internal static class MicrosoftDiscovery
{
    internal const string Scope = "https://globaldisco.crm.dynamics.com/user_impersonation";

    internal static async Task<DiscoveredConnection> PickAsync(nint owner, string? suggestedClient, bool broker,
        CancellationToken ct)
    {
        var clientId = Guid.TryParseExact(suggestedClient, "D", out var id) && id != Guid.Empty ? id :
            await IdentityPrompt.RunAsync(owner, window => DiscoveryPrompt.Client(window, ct), ct);
        var app = MicrosoftSignIn.CreateClient(clientId, null, owner, broker);
        using var state = new MicrosoftSignIn.TokenCacheState(app.UserTokenCache, null);
        using var http = new HttpClient(DataverseTransport.CreateHandler());
        var first = await app.AcquireTokenInteractive([Scope]).WithUseEmbeddedWebView(false)
            .WithPrompt(Prompt.SelectAccount).ExecuteAsync(ct);
        var selection = await ChooseAsync(clientId, first, new DataverseClient(http),
            (account, tenant) => ForAccountAsync(app, Scope, account, tenant, ct),
            (items, account, tenant) => IdentityPrompt.RunAsync(owner,
                window => DiscoveryPrompt.Choose(window, items, account, tenant, clientId, ct), ct), ct);
        return selection with { Seed = state.SignInOnly() };
    }

    internal static async Task<DiscoveredConnection> ChooseAsync(Guid clientId, AuthenticationResult signIn,
        DataverseClient client, Func<IAccount, Guid, Task<AuthenticationResult>> switchTenant,
        Func<IReadOnlyList<DataverseEnvironment>, string, Guid, Task<DiscoverySelection>> choose, CancellationToken ct)
    {
        var tenant = Validate(signIn, null, null);
        var account = signIn.Account;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            IReadOnlyList<DataverseEnvironment> items;
            try { items = await client.DiscoverAsync(tenant, signIn.AccessToken, ct); }
            catch (Exception e) when (e is DataverseException or HttpRequestException)
            {
                throw new InvalidOperationException("Studio could not list Dataverse environments. Try again or enter the environment URL.");
            }
            ct.ThrowIfCancellationRequested();
            var decision = await choose(items, account.Username ?? "Microsoft account", tenant);
            ct.ThrowIfCancellationRequested();
            if (decision.AnotherTenant is Guid other && other != Guid.Empty && other != tenant &&
                decision.Environment == null)
            {
                signIn = await switchTenant(account, other);
                tenant = Validate(signIn, account, other);
                account = signIn.Account;
                continue;
            }

            if (decision.AnotherTenant != null || decision.Environment is not { } selected ||
                selected.TenantId != tenant || !items.Contains(selected) ||
                decision.RememberSignIn && !decision.RememberEnvironment)
                throw new InvalidOperationException("Choose an environment from the current tenant.");
            var profile = EnvironmentStore.Validate(new(selected.ResourceOrigin.OriginalString, tenant,
                selected.OrganizationId, clientId, Guid.Empty, decision.DisplayName,
                decision.AccessLevel == "Unmasked" ? "Detail" : decision.AccessLevel));
            if (decision.AccessLevel == "Unmasked") profile = profile with { AccessLevel = "Unmasked" };
            return new(profile, account, decision.RememberEnvironment, decision.RememberSignIn, null);
        }
    }

    internal static async Task<AuthenticationResult> AcquireAsync(DiscoveredConnection choice, nint owner,
        bool broker, CancellationToken ct, Action<byte[]> onCache)
    {
        var target = choice.Profile;
        var app = MicrosoftSignIn.CreateClient(target.PublicClientId, target.TenantId, owner, broker);
        using var cache = new MicrosoftSignIn.TokenCacheState(app.UserTokenCache, choice.Seed);
        var result = await ForAccountAsync(app, target.Origin.AbsoluteUri + "user_impersonation",
            choice.Account, target.TenantId, ct);
        Validate(result, choice.Account, target.TenantId);
        if (choice.RememberSignIn) cache.Transfer(onCache);
        return result;
    }

    // A login hint alone is not an account check. Validate the actual result
    // even when the identity provider shows a second prompt for consent or MFA.
    internal static async Task<AuthenticationResult> ForAccountAsync(IPublicClientApplication app,
        string scope, IAccount account, Guid tenant, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            return await app.AcquireTokenSilent([scope], account).WithTenantId(tenant.ToString("D")).ExecuteAsync(ct);
        }
        catch (MsalUiRequiredException)
        {
            ct.ThrowIfCancellationRequested();
            return await app.AcquireTokenInteractive([scope]).WithTenantId(tenant.ToString("D"))
                .WithAccount(account).WithPrompt(Prompt.NoPrompt).WithUseEmbeddedWebView(false).ExecuteAsync(ct);
        }
    }

    internal static Guid Validate(AuthenticationResult result, IAccount? expected, Guid? pinnedTenant)
    {
        if (string.IsNullOrWhiteSpace(result.AccessToken) || result.ExpiresOn <= DateTimeOffset.UtcNow ||
            !Guid.TryParse(result.TenantId, out var tenant) || tenant == Guid.Empty ||
            pinnedTenant != null && pinnedTenant != tenant ||
            result.Account?.HomeAccountId?.Identifier is not { Length: > 0 } home ||
            expected != null && !home.Equals(expected.HomeAccountId?.Identifier, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Microsoft could not verify the same account and tenant. Sign in again.");
        return tenant;
    }
}
