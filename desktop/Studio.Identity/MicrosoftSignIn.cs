using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;

namespace Studio.Identity;

internal static class MicrosoftSignIn
{
    // Each attempt has its own client. Only the caller may persist a cache, after
    // Dataverse confirms the resource tenant, organization and expected user.
    internal static Task<AuthenticationResult> AcquireAsync(DesktopProfile target, nint owner, bool broker,
        byte[]? cache, CancellationToken ct, Action<byte[]> onCache, Action? onSilent = null)
    {
        IPublicClientApplication Create()
        {
            var builder = PublicClientApplicationBuilder.Create(target.PublicClientId.ToString("D"))
                .WithAuthority(AzureCloudInstance.AzurePublic, target.TenantId)
                .WithRedirectUri("http://localhost")
                .WithParentActivityOrWindow(() => owner);
            if (broker)
                builder.WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows)
                {
                    // Only consider the account from this verified environment.
                    ListOperatingSystemAccounts = false
                });
            return builder.Build();
        }

        string[] scopes = [target.Origin.AbsoluteUri + "user_impersonation"];
        return SignInAsync(Create, (app, account) => account == null
            ? app.AcquireTokenInteractive(scopes).WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount).ExecuteAsync(ct)
            : app.AcquireTokenSilent(scopes, account).ExecuteAsync(ct), cache, ct, onCache, onSilent);
    }

    internal static async Task<AuthenticationResult> SignInAsync(Func<IPublicClientApplication> create,
        Func<IPublicClientApplication, IAccount?, Task<AuthenticationResult>> acquire,
        byte[]? cache, CancellationToken ct, Action<byte[]> onCache, Action? onSilent)
    {
        ct.ThrowIfCancellationRequested();
        if (cache is { Length: > 0 })
        {
            var client = create();
            using var state = new TokenCacheState(client.UserTokenCache, cache);
            try
            {
                var accounts = (await client.GetAccountsAsync()).Take(2).ToArray();
                ct.ThrowIfCancellationRequested();
                if (accounts.Length == 1 && accounts[0].HomeAccountId?.Identifier is { Length: > 0 } id)
                {
                    var result = await acquire(client, accounts[0]);
                    ct.ThrowIfCancellationRequested();
                    if (string.Equals(id, result.Account?.HomeAccountId?.Identifier, StringComparison.OrdinalIgnoreCase))
                    {
                        onSilent?.Invoke();
                        state.Transfer(onCache);
                        return result;
                    }
                }
            }
            catch (MsalUiRequiredException) { /* Consent, MFA or sign-in is needed. */ }
            catch (UnreadableCacheException) { /* The account picker can repair this entry. */ }
        }

        // Isolate the chosen account from any stale or ambiguous accounts above.
        ct.ThrowIfCancellationRequested();
        var interactive = create();
        using var fresh = new TokenCacheState(interactive.UserTokenCache, null);
        var chosen = await acquire(interactive, null);
        ct.ThrowIfCancellationRequested();
        fresh.Transfer(onCache);
        return chosen;
    }

    private sealed class UnreadableCacheException : Exception;

    private sealed class TokenCacheState : IDisposable
    {
        private byte[]? bytes;

        internal TokenCacheState(ITokenCache cache, byte[]? initial)
        {
            bytes = initial?.ToArray();
            cache.SetBeforeAccess(args =>
            {
                if (bytes == null) return;
                try { args.TokenCache.DeserializeMsalV3(bytes, shouldClearExistingCache: true); }
                catch (Exception ex) when (ex is JsonException or MsalException or FormatException
                    or ArgumentException or InvalidOperationException or InvalidDataException)
                {
                    // Do not forward parser errors, which may contain token fragments.
                    throw new UnreadableCacheException();
                }
            });
            cache.SetAfterAccess(args =>
            {
                if (!args.HasStateChanged) return;
                var updated = args.TokenCache.SerializeMsalV3();
                Dispose();
                bytes = updated;
            });
        }

        internal void Transfer(Action<byte[]> receive)
        {
            if (bytes is not { Length: > 0 }) return;
            receive(bytes);
            bytes = null;
        }

        public void Dispose()
        {
            if (bytes != null) CryptographicOperations.ZeroMemory(bytes);
            bytes = null;
        }
    }
}
