using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Broker;
using Studio.Dataverse;

namespace Studio.Identity;

/// <summary>Native host only. The host owns and clears its active lease when signing out.</summary>
public sealed record LiveAccess(VerifiedEnvironment Target, [property: JsonIgnore] string Token,
    string Account, DateTimeOffset Expires, bool Application)
{
    public override string ToString() => "Verified desktop access";
}

public interface IDesktopIdentity : IDisposable
{
    bool CanSignIn { get; }
    bool CanUseApplication { get; }
    bool Remembered { get; }
    string? EnvironmentName { get; }
    string AccessLevel { get; }
    void SignOut();
    void Forget();
    Task<LiveAccess> ConnectAsync(nint owner, string method, bool remember, CancellationToken ct);
}

public sealed class DesktopIdentity : IDesktopIdentity
{
    private readonly DesktopProfile? profile;
    private readonly CredentialStore? saved;
    private readonly object gate = new();
    private CancellationTokenSource? active;
    private bool disposed;

    public DesktopIdentity(string dataDirectory)
        : this(dataDirectory, DesktopProfile.Load(dataDirectory, Environment.GetEnvironmentVariable)) { }

    public static DesktopIdentity Offline(string dataDirectory) => new(dataDirectory, null);

    internal DesktopIdentity(string dataDirectory, DesktopProfile? profile)
    {
        this.profile = profile;
        if (CanUseApplication) saved = new(dataDirectory, profile!.StorageKey);
    }

    public bool LiveConfigured => profile != null;
    public bool CanSignIn => profile != null && profile.PublicClientId != Guid.Empty;
    public bool CanUseApplication => profile != null && profile.ApplicationId != Guid.Empty;
    public bool Remembered => saved?.Exists == true;
    public string? EnvironmentName => profile?.DisplayName ?? profile?.Origin.Host;
    public string AccessLevel => profile?.AccessLevel ?? "Metadata";

    public void SignOut() => Stop(null);
    public void Forget() => Stop(saved);
    public void Dispose() => Stop(null, true);

    private void Stop(CredentialStore? forget, bool disposing = false)
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = disposing;
            active?.Cancel();
            try { forget?.Forget(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException("Windows could not remove the saved credential. Check storage access.");
            }
        }
    }

    public Task<LiveAccess> ConnectAsync(nint owner, string method, bool remember, CancellationToken ct) =>
        RunAsync(async token =>
        {
            if (profile == null) throw new InvalidOperationException("No Dataverse environment is configured.");
            bool personal = method is "microsoft" or "browser";
            if (personal ? !CanSignIn : saved == null || method is not ("secret" or "pfx" or "installed" or "reconnect"))
                throw new InvalidOperationException("This sign-in method is not configured.");
            IdentityPrompt.RequireOwner(owner);
            using var credential = personal ? null : await IdentityPrompt.RunAsync(owner,
                window => IdentityPrompt.Application(window, profile, method, remember, saved!, token), token);
            token.ThrowIfCancellationRequested();
            var result = personal
                ? await PersonalAsync(profile, owner, method == "microsoft", token)
                : await ApplicationAsync(profile, credential!, token);
            if (string.IsNullOrEmpty(result.AccessToken) || result.ExpiresOn <= DateTimeOffset.UtcNow ||
                ((personal || !string.IsNullOrEmpty(result.TenantId)) &&
                    (!Guid.TryParse(result.TenantId, out var tenant) || tenant != profile.TenantId)))
                throw new InvalidOperationException("Microsoft sign-in did not verify the expected tenant.");

            using var http = new HttpClient(DataverseTransport.CreateHandler());
            var verified = await VerifyAsync(new DataverseClient(http), profile, result.AccessToken,
                credential?.ExpectedUser, token);
            if (credential != null && remember && method != "reconnect")
                Save(saved!, credential, verified.UserId, token);
            var label = personal ? (result.Account?.Username ?? "Microsoft account") : "Application user";
            return new LiveAccess(verified, result.AccessToken, label, result.ExpiresOn, !personal);
        }, ct);

    // RetrieveCurrentOrganization and WhoAmI bind both kinds of tokens to the pinned environment
    // before the metadata probe. No global discovery or reads of other organizations.
    internal static async Task<VerifiedEnvironment> VerifyAsync(DataverseClient dataverse, DesktopProfile profile,
        string accessToken, Guid? expectedUser, CancellationToken ct)
    {
        var identity = await dataverse.IdentifyApplicationAsync(profile.TenantId, profile.Origin, accessToken, ct);
        profile.Check(identity, expectedUser);
        var verified = await dataverse.VerifyAsync(identity.Environment, accessToken, false, ct);
        profile.Check(verified, identity.UserId);
        return verified;
    }

    private static Task<AuthenticationResult> PersonalAsync(DesktopProfile target, nint owner, bool broker,
        CancellationToken ct)
    {
        var app = PublicClientApplicationBuilder.Create(target.PublicClientId.ToString("D"))
            .WithAuthority(AzureCloudInstance.AzurePublic, target.TenantId)
            .WithRedirectUri("http://localhost")
            .WithParentActivityOrWindow(() => owner);
        if (broker) app.WithBroker(new BrokerOptions(BrokerOptions.OperatingSystems.Windows));
        return app.Build().AcquireTokenInteractive([target.Origin.AbsoluteUri + "user_impersonation"])
            .WithUseEmbeddedWebView(false).WithPrompt(Prompt.SelectAccount).ExecuteAsync(ct);
    }

    internal static async Task<AuthenticationResult> ApplicationAsync(DesktopProfile target, DesktopCredential credential,
        CancellationToken ct)
    {
        var app = ConfidentialClientApplicationBuilder.Create(target.ApplicationId.ToString("D"))
            .WithAuthority(AzureCloudInstance.AzurePublic, target.TenantId);
        using var certificate = credential.Kind == CredentialKind.Secret ? null : credential.Certificate();
        if (certificate != null) app.WithCertificate(certificate);
        else app.WithClientSecret(Encoding.UTF8.GetString(credential.Value));
        // A new client per attempt prevents a previous successful token from validating a new secret.
        return await app.Build().AcquireTokenForClient([target.Origin.AbsoluteUri + ".default"])
            .WithForceRefresh(true).ExecuteAsync(ct);
    }

    private void Save(CredentialStore store, DesktopCredential credential, Guid user, CancellationToken ct)
    {
        lock (gate)
        {
            ct.ThrowIfCancellationRequested();
            store.Save(credential, user);
        }
    }

    private async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        attempt.CancelAfter(TimeSpan.FromMinutes(5));
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (active != null) throw new InvalidOperationException("A connection is already in progress.");
            active = attempt;
        }
        try
        {
            var result = await action(attempt.Token);
            attempt.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (MsalClientException ex) when (ex.ErrorCode == MsalError.AuthenticationCanceledError)
        {
            throw new OperationCanceledException();
        }
        catch (Exception ex) when (ex is MsalException or HttpRequestException)
        {
            throw new InvalidOperationException("Microsoft sign-in failed. Check the registration, account, credential and network.");
        }
        catch (DataverseException ex)
        {
            throw new InvalidOperationException(ex.StatusCode == 403
                ? "This identity cannot read trace metadata in this environment."
                : "Studio could not verify the configured environment and access to trace metadata.");
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException or NotSupportedException
                                   or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new InvalidOperationException("Studio could not use this credential. Check the certificate, password or Windows storage.");
        }
        finally { lock (gate) active = null; }
    }
}
