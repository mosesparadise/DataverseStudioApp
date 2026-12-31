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
    [JsonIgnore] internal DesktopProfile? NextProfile { get; init; }
    [JsonIgnore] internal bool SaveEnvironment { get; init; }
    public override string ToString() => "Verified desktop access";
}

public interface IDesktopIdentity : IDisposable
{
    bool ConfigLocked => false;
    bool TemporaryEnvironment => false;
    bool SavedEnvironment => false;
    string? SavedEnvironmentName => null;
    void Accept(LiveAccess access) { }
    void RemoveEnvironment() => throw new InvalidOperationException();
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
    private readonly string dataDirectory;
    private readonly EnvironmentStore store;
    private DesktopProfile? persisted;
    private DesktopProfile? profile;
    private CredentialStore? saved;
    private readonly object gate = new();
    private CancellationTokenSource? active;
    private bool disposed;

    public DesktopIdentity(string dataDirectory) : this(dataDirectory, false) { }

    public DesktopIdentity(string dataDirectory, bool localTest)
    {
        this.dataDirectory = dataDirectory;
        store = new(dataDirectory);
        // Explicit deployment configuration only. Legacy development variables and files
        // cannot silently seed a user's first release launch.
        ConfigLocked = Environment.GetEnvironmentVariable("STUDIO_DESKTOP_MANAGED") == "1";
        if (ConfigLocked)
        {
            persisted = DesktopProfile.ReadManaged(Environment.GetEnvironmentVariable);
        }
        else
        {
            persisted = store.Load();
#if DEBUG
            if (localTest && persisted == null)
                persisted = DesktopProfile.Load(dataDirectory, Environment.GetEnvironmentVariable);
#endif
        }
        SetProfile(persisted);
    }

    public static DesktopIdentity Offline(string dataDirectory) => new(dataDirectory, null) { ConfigLocked = true };

    internal DesktopIdentity(string dataDirectory, DesktopProfile? profile)
    {
        this.dataDirectory = dataDirectory;
        store = new(dataDirectory);
        persisted = profile;
        SetProfile(profile);
    }

    private void SetProfile(DesktopProfile? target, bool temporary = false)
    {
        profile = target;
        TemporaryEnvironment = temporary;
        saved = CanUseApplication && !temporary ? new(dataDirectory, target!.StorageKey, selfService: SavedEnvironment) : null;
    }

    public bool ConfigLocked { get; private init; }
    public bool TemporaryEnvironment { get; private set; }
    public bool SavedEnvironment => !ConfigLocked && File.Exists(store.FilePath);
    public string? SavedEnvironmentName => SavedEnvironment ? persisted?.DisplayName ?? persisted?.Origin.Host : null;
    public bool LiveConfigured => CanSignIn || CanUseApplication;
    public bool CanSignIn => profile != null && profile.PublicClientId != Guid.Empty;
    public bool CanUseApplication => profile != null && profile.ApplicationId != Guid.Empty;
    public bool Remembered => saved?.Exists == true;
    public string? EnvironmentName => profile?.DisplayName ?? profile?.Origin.Host;
    public string AccessLevel => profile?.AccessLevel ?? "Metadata";

    // DesktopSession calls this only after checking scope, cancellation and expiry under its gate.
    public void Accept(LiveAccess verified)
    {
        if (verified.NextProfile is not { } target) return;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (ConfigLocked || verified.Expires <= DateTimeOffset.UtcNow) throw new InvalidOperationException();
            target.Check(verified.Target, null);
            if (verified.SaveEnvironment)
            {
                store.Replace(persisted, target);
                persisted = target;
            }
            SetProfile(target, !verified.SaveEnvironment);
        }
    }

    public void RemoveEnvironment()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (ConfigLocked || !SavedEnvironment) throw new InvalidOperationException();
            active?.Cancel();
            store.Replace(persisted, null);
            persisted = null;
            SetProfile(null);
        }
    }

    public void SignOut()
    {
        lock (gate)
        {
            Stop(null);
            if (TemporaryEnvironment) SetProfile(persisted);
        }
    }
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
            var setup = method == "connectionString";
            if (setup && (ConfigLocked || remember))
                throw new InvalidOperationException("This connection method is not available.");
            IdentityPrompt.RequireOwner(owner);
            using var input = setup
                ? await IdentityPrompt.RunAsync(owner, window => ConnectionPrompt.Show(window, token), token)
                : null;
            var target = input == null ? profile : await ResolveAsync(input, token);
            if (target == null) throw new InvalidOperationException("No Dataverse environment is configured.");
            var selected = input?.Method ?? method;
            bool personal = selected is "microsoft" or "browser";
            if (personal ? target.PublicClientId == Guid.Empty :
                target.ApplicationId == Guid.Empty || selected is not ("secret" or "pfx" or "installed" or "reconnect"))
                throw new InvalidOperationException("This sign-in method is not configured.");
            var credentials = setup ? null : saved;
            if ((!personal && remember || selected == "reconnect") && credentials == null)
                throw new InvalidOperationException("Save this environment before remembering or reusing credentials.");

            using var prompted = personal || input?.Credential != null ? null :
                await IdentityPrompt.RunAsync(owner, window => IdentityPrompt.Application(
                    window, target, selected, remember, credentials, token), token);
            var credential = input?.Credential ?? prompted;
            token.ThrowIfCancellationRequested();
            var result = personal
                ? await PersonalAsync(target, owner, selected == "microsoft", token)
                : await ApplicationAsync(target, credential!, token);
            if (string.IsNullOrEmpty(result.AccessToken) || result.ExpiresOn <= DateTimeOffset.UtcNow ||
                ((personal || !string.IsNullOrEmpty(result.TenantId)) &&
                    (!Guid.TryParse(result.TenantId, out var tenant) || tenant != target.TenantId)))
                throw new InvalidOperationException("Microsoft sign-in did not verify the expected tenant.");

            using var http = new HttpClient(DataverseTransport.CreateHandler());
            var verified = await VerifyAsync(new DataverseClient(http), target, result.AccessToken,
                credential?.ExpectedUser, token, discoverOrganization: input != null && input.OrganizationId == null);
            if (credential != null && remember && selected != "reconnect")
                Save(credentials!, credential, verified.UserId, token);
            var label = personal ? (result.Account?.Username ?? "Microsoft account") : "Application user";
            return new LiveAccess(verified, result.AccessToken, label, result.ExpiresOn, !personal)
            {
                NextProfile = input == null ? null : target with { OrganizationId = verified.Environment.OrganizationId },
                SaveEnvironment = input?.RememberEnvironment == true
            };
        }, ct);

    internal static async Task<DesktopProfile> ResolveAsync(ConnectionInput input, CancellationToken ct)
    {
        var tenant = input.TenantId ?? await DataverseTransport.DiscoverTenantAsync(input.Origin, ct);
        var personal = input.Method is "microsoft" or "browser";
        return new DesktopProfile(input.Origin, tenant, input.OrganizationId ?? Guid.Empty,
            personal ? input.ClientId : Guid.Empty, personal ? Guid.Empty : input.ClientId)
            { DisplayName = input.DisplayName, AccessLevel = input.AccessLevel };
    }

    // RetrieveCurrentOrganization and WhoAmI bind both kinds of tokens to the pinned environment
    // before the metadata probe. No global discovery or reads of other organizations.
    internal static async Task<VerifiedEnvironment> VerifyAsync(DataverseClient dataverse, DesktopProfile profile,
        string accessToken, Guid? expectedUser, CancellationToken ct, bool discoverOrganization = false)
    {
        var identity = await dataverse.IdentifyApplicationAsync(profile.TenantId, profile.Origin, accessToken, ct);
        if (discoverOrganization && profile.OrganizationId == Guid.Empty && identity.Environment.OrganizationId != Guid.Empty)
            profile = profile with { OrganizationId = identity.Environment.OrganizationId };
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
            throw new InvalidOperationException(ex.Code == "tenant_discovery"
                ? "Could not discover the resource tenant. Include TenantId in the connection string and retry."
                : ex.StatusCode == 403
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
