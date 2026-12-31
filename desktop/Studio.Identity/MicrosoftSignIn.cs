using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;

namespace Studio.Identity;

internal static class MicrosoftSignIn
{
    internal static IPublicClientApplication CreateClient(Guid clientId, Guid? tenantId, nint owner, bool broker)
    {
        var builder = PublicClientApplicationBuilder.Create(clientId.ToString("D"))
            .WithRedirectUri("http://localhost")
            .WithParentActivityOrWindow(() => owner);
        if (tenantId is Guid tenant) builder.WithAuthority(AzureCloudInstance.AzurePublic, tenant);
        else builder.WithAuthority(AzureCloudInstance.AzurePublic, AadAuthorityAudience.AzureAdMultipleOrgs);
        if (broker)
            builder.WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows)
            {
                // Don't silently select an unrelated Windows account.
                ListOperatingSystemAccounts = false
            });
        return builder.Build();
    }

    // Each attempt has its own client. Only the caller may persist a cache, after
    // Dataverse confirms the resource tenant, organization and expected user.
    internal static Task<AuthenticationResult> AcquireAsync(DesktopProfile target, nint owner, bool broker,
        byte[]? cache, CancellationToken ct, Action<byte[]> onCache, Action? onSilent = null)
    {
        IPublicClientApplication Create() => CreateClient(target.PublicClientId, target.TenantId, owner, broker);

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

    internal sealed class TokenCacheState : IDisposable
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

        // A discovery session may have visited more than one tenant. Seed a new
        // resource client with sign-in state only, never a discovery bearer.
        internal byte[]? SignInOnly()
        {
            if (bytes is not { Length: > 0 }) return null;
            using var document = JsonDocument.Parse(bytes);
            using var buffer = new MemoryStream(bytes.Length);
            try
            {
                using (var writer = new Utf8JsonWriter(buffer))
                {
                    writer.WriteStartObject();
                    foreach (var section in document.RootElement.EnumerateObject())
                        if (section.Name is "Account" or "RefreshToken" or "IdToken" or "AppMetadata")
                            section.WriteTo(writer);
                    writer.WriteEndObject();
                }
                return buffer.ToArray();
            }
            finally { CryptographicOperations.ZeroMemory(buffer.GetBuffer()); }
        }

        public void Dispose()
        {
            if (bytes != null) CryptographicOperations.ZeroMemory(bytes);
            bytes = null;
        }
    }
}
