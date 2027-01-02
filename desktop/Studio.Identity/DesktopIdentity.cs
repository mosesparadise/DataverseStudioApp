using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Identity.Client;
using Studio.Dataverse;

namespace Studio.Identity;

/// <summary>Native host only. The host owns and clears its active lease when signing out.</summary>
public sealed record LiveAccess(VerifiedEnvironment Target, [property: JsonIgnore] string Token,
    string Account, DateTimeOffset Expires, bool Application)
{
    [JsonIgnore] internal DesktopProfile? NextProfile { get; init; }
    [JsonIgnore] internal bool SaveEnvironment { get; init; }
    [JsonIgnore] internal Guid? SavedId { get; init; }
    [JsonIgnore] internal Guid? Revision { get; init; }
    [JsonIgnore] internal bool Browser { get; init; }
    [JsonIgnore] internal byte[]? ProtectedSignIn { get; init; }
    public override string ToString() => "Verified desktop access";
}

public sealed record SavedEnvironmentInfo(Guid Id, string Name, string Host, Guid ClientId,
    string AccessLevel, bool Application, bool Remembered, bool Browser);

public interface IDesktopIdentity : IDisposable
{
    Task<LiveAccess> SetupAsync(nint owner, string setupMethod, CancellationToken ct)
        => throw new InvalidOperationException();
    IReadOnlyList<SavedEnvironmentInfo> Environments => [];
    Guid? SelectedEnvironmentId => null;
    string? StorageWarning => null;
    Task<LiveAccess> ConnectSavedAsync(nint owner, Guid environmentId, string method, bool remember, CancellationToken ct)
        => throw new InvalidOperationException();
    void RemoveEnvironment(Guid environmentId) => throw new InvalidOperationException();
    void Forget(Guid environmentId) => throw new InvalidOperationException();
    void EndSession() => SignOut();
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
    void MaskDetails();
    void SignOut();
    void Forget();
    Task<LiveAccess> ConnectAsync(nint owner, string method, bool remember, CancellationToken ct);
}

public sealed class DesktopIdentity : IDesktopIdentity
{
    private readonly string dataDirectory;
    private readonly EnvironmentStore legacy;
    private readonly EnvironmentCatalog catalog;
    private DesktopProfile? persisted;
    private DesktopProfile? profile;
    private SavedTarget? selected;
    private CredentialStore? saved;
    private readonly object gate = new();
    private CancellationTokenSource? active;
    private Guid? connectedCaller;
    private bool disposed;

    public DesktopIdentity(string dataDirectory) : this(dataDirectory, false) { }

    public DesktopIdentity(string dataDirectory, bool localTest, string? sharedDirectory = null)
    {
        this.dataDirectory = dataDirectory;
        legacy = new(dataDirectory);
        catalog = new(sharedDirectory ?? dataDirectory);
        ConfigLocked = Environment.GetEnvironmentVariable("STUDIO_DESKTOP_MANAGED") == "1";
        if (ConfigLocked)
        {
            persisted = DesktopProfile.ReadManaged(Environment.GetEnvironmentVariable);
        }
        else
        {
            try { selected = catalog.Import(dataDirectory, sharedDirectory != null); }
            catch (Exception e) when (StorageError(e)) { /* Keep temporary connection setup available. */ }
            persisted = selected?.Profile;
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
        legacy = new(dataDirectory);
        catalog = new(dataDirectory);
        persisted = profile;
        SetProfile(profile);
    }

    private static bool StorageError(Exception e) => e is IOException or UnauthorizedAccessException
        or InvalidDataException or CryptographicException;

    private void SetProfile(DesktopProfile? target, bool temporary = false)
    {
        profile = target;
        TemporaryEnvironment = temporary;
        saved = CanUseApplication && !temporary && selected == null ? new(dataDirectory, target!.StorageKey) : null;
    }

    private void Select(SavedTarget? target)
    {
        selected = target;
        persisted = target?.Profile;
        if (!TemporaryEnvironment) SetProfile(persisted);
    }

    public string? StorageWarning { get; private set; }

    public IReadOnlyList<SavedEnvironmentInfo> Environments
    {
        get
        {
            lock (gate)
            {
                if (ConfigLocked) return [];
                try
                {
                    var items = catalog.List();
                    StorageWarning = null;
                    if (connectedCaller == null && !TemporaryEnvironment && (selected != null || items.Count > 0))
                        Select(items.Find(e => e.Id == selected?.Id) ?? items.FirstOrDefault());
                    return items.Select(t => t.Summary).ToArray();
                }
                catch (Exception e) when (StorageError(e))
                {
                    StorageWarning = "Windows could not read the saved environments. Check local storage and refresh, or connect for this session only.";
                    return [];
                }
            }
        }
    }

    public Guid? SelectedEnvironmentId => TemporaryEnvironment ? null : selected?.Id;
    public bool ConfigLocked { get; private init; }
    public bool TemporaryEnvironment { get; private set; }
    public bool SavedEnvironment => !ConfigLocked && (selected != null || File.Exists(legacy.FilePath));
    public string? SavedEnvironmentName => SavedEnvironment ? persisted?.DisplayName ?? persisted?.Origin.Host : null;
    public bool LiveConfigured => CanSignIn || CanUseApplication;
    public bool CanSignIn => profile != null && profile.PublicClientId != Guid.Empty;
    public bool CanUseApplication => profile != null && profile.ApplicationId != Guid.Empty;
    public bool Remembered => CanUseApplication && !TemporaryEnvironment && (selected?.SignIn != null || saved?.Exists == true);
    public string? EnvironmentName => profile?.DisplayName ?? profile?.Origin.Host;
    public string AccessLevel => profile?.AccessLevel ?? "Metadata";

    public void MaskDetails()
    {
        lock (gate) profile = profile?.WithoutSessionAccess();
    }

    // This is the only self-service write after a connection. The host has already checked
    // scope, expiry and cancellation. No plaintext credential crosses the async commit boundary.
    public void Accept(LiveAccess verified)
    {
        if (verified.NextProfile is not { } target)
        {
            MaskDetails();
            return;
        }
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (ConfigLocked || verified.Expires <= DateTimeOffset.UtcNow ||
                verified.Application != (target.ApplicationId != Guid.Empty)) throw new InvalidOperationException();
            target.Check(verified.Target, null);
            if (verified.SaveEnvironment)
            {
                try
                {
                    selected = catalog.Save(target.WithoutSessionAccess(), verified.Browser, verified.ProtectedSignIn,
                        verified.SavedId, verified.Revision);
                }
                catch (CryptographicException) { throw new InvalidDataException(); }
                persisted = selected.Profile;
            }
            SetProfile(target, !verified.SaveEnvironment);
            connectedCaller = verified.Target.UserId;
        }
    }

    public void RemoveEnvironment()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (ConfigLocked || !SavedEnvironment) throw new InvalidOperationException();
            if (selected != null) { RemoveEnvironment(selected.Id); return; }
            legacy.Remove();
            EndSession();
        }
    }

    public void RemoveEnvironment(Guid environmentId) => ChangeSaved(environmentId, false);
    public void Forget(Guid environmentId) => ChangeSaved(environmentId, true);

    private void ChangeSaved(Guid id, bool forget)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (ConfigLocked || id == Guid.Empty) throw new InvalidOperationException();
            var next = catalog.Remove(id, forget);
            if (selected?.Id != id) return;
            if (!TemporaryEnvironment)
            {
                active?.Cancel();
                connectedCaller = null;
            }
            Select(next);
        }
    }

    public void SignOut()
    {
        lock (gate)
        {
            try
            {
                if (connectedCaller is Guid caller && !TemporaryEnvironment && selected != null && CanSignIn)
                    Select(catalog.SignOutMicrosoft(selected, caller));
            }
            catch (Exception e) when (StorageError(e))
            {
                throw new InvalidOperationException("Windows could not forget this sign-in. Try again or remove the saved environment.");
            }
            finally { EndSession(); }
        }
    }

    public void EndSession()
    {
        lock (gate)
        {
            Stop(null);
            connectedCaller = null;
            SetProfile(persisted);
        }
    }

    public void Forget()
    {
        lock (gate)
        {
            if (SelectedEnvironmentId is Guid id) Forget(id);
            else Stop(saved);
        }
    }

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

    public Task<LiveAccess> ConnectAsync(nint owner, string method, bool remember, CancellationToken ct)
        => ConnectCoreAsync(owner, null, method, remember, ct);

    public Task<LiveAccess> SetupAsync(nint owner, string setupMethod, CancellationToken ct)
    {
        if (setupMethod is not ("discover" or "discoverBrowser") && !ConnectionInput.IsSetupMethod(setupMethod))
            throw new InvalidOperationException("Choose a sign-in method.");
        return ConnectCoreAsync(owner, null, "connectionString", false, ct, setupMethod);
    }

    public Task<LiveAccess> ConnectSavedAsync(nint owner, Guid environmentId, string method, bool remember, CancellationToken ct)
        => ConnectCoreAsync(owner, environmentId, method, remember, ct);

    private Task<LiveAccess> ConnectCoreAsync(nint owner, Guid? id, string method, bool remember, CancellationToken ct,
        string? setupMethod = null) =>
        RunAsync(async token =>
        {
            var setup = method == "connectionString";
            var quick = method is "saved" or "changeAccess";
            if (setup && (ConfigLocked || remember || id != null) ||
                id != null && (ConfigLocked || id == Guid.Empty || method == "reconnect") ||
                quick && (id == null || remember))
                throw new InvalidOperationException("This connection method is not available.");
            IdentityPrompt.RequireOwner(owner);
            IReadOnlyList<SavedTarget>? setupSnapshot = null;
            if (setup)
            {
                try { setupSnapshot = catalog.CaptureForSetup(); }
                catch (Exception e) when (StorageError(e)) { /* Still allow temporary connections. */ }
            }
            var discovering = setupMethod is "discover" or "discoverBrowser";
            var suggestedClient = discovering || setupMethod is "microsoft" or "browser" ? catalog.SuggestPublicClient() : null;
            using var discovery = discovering
                ? await MicrosoftDiscovery.PickAsync(owner, suggestedClient, setupMethod == "discover", token) : null;
            using var input = setup && !discovering
                ? await IdentityPrompt.RunAsync(owner, window => ConnectionPrompt.Show(window, token, setupMethod, suggestedClient), token)
                : null;
            var entry = setup ? null : id is Guid key ? catalog.Get(key) :
                SelectedEnvironmentId is Guid current ? catalog.Get(current) : null;
            if (id == null && entry != null && entry.Revision != selected?.Revision)
                throw EnvironmentCatalog.Changed();
            var target = input != null ? await ResolveAsync(input, token) :
                discovery?.Profile ?? entry?.Profile ?? profile?.WithoutSessionAccess();
            if (target == null) throw new InvalidOperationException("No Dataverse environment is configured.");
            var selectedMethod = setupMethod switch
            {
                "discover" => "microsoft",
                "discoverBrowser" => "browser",
                _ when quick && target.ApplicationId != Guid.Empty => "reconnect",
                _ when quick => entry!.Browser ? "browser" : "microsoft",
                _ => input?.Method ?? method
            };
            bool personal = selectedMethod is "microsoft" or "browser";
            if (personal ? target.PublicClientId == Guid.Empty :
                target.ApplicationId == Guid.Empty || selectedMethod is not ("secret" or "pfx" or "installed" or "reconnect"))
                throw new InvalidOperationException("This sign-in method is not configured.");
            var retain = discovery?.RememberSignIn ?? input?.RememberSignIn ?? remember;
            var saveEnvironment = discovery?.RememberEnvironment ?? input?.RememberEnvironment ?? entry != null;
            if (setup && saveEnvironment && setupSnapshot == null)
                throw new InvalidOperationException("Studio could not read saved environments. Refresh the list or connect for this session only.");
            var credentials = setup || entry != null ? null : saved;
            if (retain && !saveEnvironment && (personal || credentials == null) ||
                selectedMethod == "reconnect" && entry?.SignIn == null && credentials?.Exists != true)
                throw new InvalidOperationException("Save this environment before remembering or reusing credentials.");

            if (method == "changeAccess")
            {
                var promptProfile = id == SelectedEnvironmentId && AccessLevel == "Unmasked"
                    ? entry!.Profile with { AccessLevel = "Unmasked" } : entry!.Profile;
                var level = await IdentityPrompt.RunAsync(owner,
                    window => DiscoveryPrompt.ChangeAccess(window, promptProfile, token), token);
                target = target with { AccessLevel = level };
            }

            using var prompted = personal || input?.Credential != null ? null :
                await IdentityPrompt.RunAsync(owner, window => IdentityPrompt.Application(
                    window, target, selectedMethod, retain, credentials, token, entry), token);
            var credential = input?.Credential ?? prompted;
            token.ThrowIfCancellationRequested();
            byte[]? cache = null, refreshed = null;
            try
            {
                Guid? expectedUser = credential?.ExpectedUser;
                if (personal && quick && entry?.SignIn != null)
                {
                    cache = SavedSignIn.Cache(entry, out var expected);
                    expectedUser = expected;
                    retain = true;
                }
                var result = discovery != null
                    ? await MicrosoftDiscovery.AcquireAsync(discovery, owner, selectedMethod == "microsoft",
                        token, bytes => refreshed = bytes)
                    : personal
                    ? await MicrosoftSignIn.AcquireAsync(target, owner, selectedMethod == "microsoft", cache,
                        token, bytes => refreshed = bytes)
                    : await ApplicationAsync(target, credential!, token);
                if (string.IsNullOrEmpty(result.AccessToken) || result.ExpiresOn <= DateTimeOffset.UtcNow ||
                    ((personal || !string.IsNullOrEmpty(result.TenantId)) &&
                        (!Guid.TryParse(result.TenantId, out var tenant) || tenant != target.TenantId)))
                    throw new InvalidOperationException("Microsoft sign-in did not verify the expected tenant.");

                using var http = new HttpClient(DataverseTransport.CreateHandler());
                var verified = await VerifyAsync(new DataverseClient(http), target, result.AccessToken,
                    expectedUser, token, discoverOrganization: input != null && input.OrganizationId == null);
                token.ThrowIfCancellationRequested();
                target = target with { OrganizationId = verified.Environment.OrganizationId };
                var expectedEntry = entry ?? setupSnapshot?.FirstOrDefault(item => item.Matches(target));
                byte[]? protectedData = null;
                if (retain && credentials != null && credential != null) Save(credentials, credential, verified.UserId, token);
                else if (retain)
                {
                    var value = personal ? refreshed : credential?.Value;
                    if (value == null) throw new InvalidOperationException("Microsoft did not provide a reusable sign-in.");
                    protectedData = SavedSignIn.Protect(target.WithoutSessionAccess(), verified.UserId, value, credential?.Kind);
                }
                var label = personal ? (result.Account?.Username ?? "Microsoft account") : "Application user";
                return new LiveAccess(verified, result.AccessToken, label, result.ExpiresOn, !personal)
                {
                    NextProfile = setup || entry != null ? target : null,
                    SaveEnvironment = saveEnvironment,
                    SavedId = expectedEntry?.Id, Revision = expectedEntry?.Revision, ProtectedSignIn = protectedData,
                    Browser = selectedMethod == "browser"
                };
            }
            finally
            {
                if (cache != null) CryptographicOperations.ZeroMemory(cache);
                if (refreshed != null) CryptographicOperations.ZeroMemory(refreshed);
            }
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
    // before the metadata probe. No reads of unselected organizations.
    internal static async Task<VerifiedEnvironment> VerifyAsync(DataverseClient dataverse, DesktopProfile profile,
        string accessToken, Guid? expectedUser, CancellationToken ct, bool discoverOrganization = false)
    {
        var identity = await dataverse.IdentifyApplicationAsync(profile.TenantId, profile.Origin, accessToken, ct);
        if (discoverOrganization && profile.OrganizationId == Guid.Empty && identity.Environment.OrganizationId != Guid.Empty)
            profile = profile with { OrganizationId = identity.Environment.OrganizationId };
        profile.Check(identity, expectedUser);
        // An enrolled organization may forbid even the one-row local audit probe.
        // The managed API will independently check the human and its Dataverse caller.
        using var route = AuditEnabled ? AuditRegistration(identity.Environment) : null;
        VerifiedEnvironment verified;
        try
        {
            verified = AuditEnabled && route == null
                ? await dataverse.VerifyDesktopAsync(identity.Environment, accessToken, false, ct)
                : await dataverse.VerifyAsync(identity.Environment, accessToken, false, ct);
        }
        catch (DataverseException ex) when (route != null && ex.StatusCode == 403 && ex.Code == "forbidden")
        {
            verified = identity with { TraceAccess = false };
        }
        profile.Check(verified, identity.UserId);
        return verified;
    }

    public static bool AuditEnabled => Environment.GetEnvironmentVariable("DATAVERSE_STUDIO_AUDIT") == "1";

    public static Microsoft.Win32.RegistryKey? AuditRegistration(DataverseEnvironment env) =>
        Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
            $@"SOFTWARE\DataverseStudio\Audit\{env.TenantId:D}\{env.OrganizationId:D}");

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

    internal async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct,
        TimeSpan? timeout = null)
    {
        ct.ThrowIfCancellationRequested();
        using var deadline = new CancellationTokenSource(timeout ?? TimeSpan.FromMinutes(5));
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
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
        catch (Exception ex) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested &&
            ex is OperationCanceledException or MsalException or HttpRequestException)
        {
            throw new TimeoutException("The connection request timed out.");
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
