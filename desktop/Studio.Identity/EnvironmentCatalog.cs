using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Studio.Dataverse;

namespace Studio.Identity;

internal sealed record SavedTarget(Guid Id, Guid Revision, DesktopProfile Profile, bool Browser, byte[]? SignIn)
{
    internal SavedEnvironmentInfo Summary => new(Id, Profile.DisplayName ?? Profile.Origin.Host, Profile.Origin.Host,
        Profile.ApplicationId == Guid.Empty ? Profile.PublicClientId : Profile.ApplicationId, Profile.AccessLevel,
        Profile.ApplicationId != Guid.Empty, SignIn != null, Browser);

    internal bool Matches(DesktopProfile other) => Profile.TenantId == other.TenantId &&
        Profile.OrganizationId == other.OrganizationId && Profile.Origin == other.Origin &&
        Profile.PublicClientId == other.PublicClientId && Profile.ApplicationId == other.ApplicationId;
}

// All three applications use one Windows-user catalog. FileShare.None serializes
// read/modify/write across processes. Never hold the lock through an auth prompt or network call.
internal sealed class EnvironmentCatalog(string directory)
{
    private sealed record Row(Guid Id, Guid Revision, EnvironmentStore.Settings Target, bool Browser, byte[]? SignIn);
    private sealed record Contents(int Version, Row[] Items);
    private static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 5, AllowDuplicateProperties = false, RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true
    };
    private const int MaxFileSize = 32 * 1024 * 1024;
    private static readonly byte[] Purpose = "Studio.Desktop|catalog|v1"u8.ToArray();
    internal string FilePath { get; } = Path.Combine(directory, "environments.bin");

    // An editable suggestion for interactive sign-in only. Never infer a client
    // from an application credential, another tenant's URL, or trial settings.
    internal string? SuggestPublicClient()
    {
        try
        {
            var path = Path.Combine(directory, "public-client-id.txt");
            if (File.Exists(path))
            {
                if (new FileInfo(path).Length > 128) return null;
                return Guid.TryParseExact(File.ReadAllText(path).Trim(), "D", out var id) && id != Guid.Empty
                    ? id.ToString("D") : null;
            }
            var clients = List().Select(e => e.Profile.PublicClientId).Where(id => id != Guid.Empty)
                .Distinct().Take(2).ToArray();
            return clients.Length == 1 ? clients[0].ToString("D") : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        { return null; }
    }

    private FileStream Enter()
    {
        Directory.CreateDirectory(directory);
        for (var i = 0; ; i++)
        {
            try { return File.Open(FilePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when ((e.HResult & 0xffff) == 32 && i < 75) { Thread.Sleep(20); }
        }
    }

    private List<SavedTarget> Read()
    {
        try
        {
            using var stream = File.OpenRead(FilePath);
            if (stream.Length is <= 0 or > MaxFileSize) throw new InvalidDataException();
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            var clear = ProtectedData.Unprotect(bytes, Purpose, DataProtectionScope.CurrentUser);
            Contents? data;
            try { data = JsonSerializer.Deserialize<Contents>(clear, Json); }
            finally { CryptographicOperations.ZeroMemory(clear); }
            if (data?.Version != 1) throw new InvalidDataException();
            var result = new List<SavedTarget>();
            var ids = new HashSet<Guid>();
            foreach (var row in data.Items)
            {
                if (row == null || row.Id == Guid.Empty || !ids.Add(row.Id) || row.Revision == Guid.Empty ||
                    row.SignIn is { Length: 0 } || row.Browser && row.Target.ApplicationId != Guid.Empty)
                    throw new InvalidDataException();
                var profile = EnvironmentStore.Validate(row.Target);
                if (result.Any(r => r.Matches(profile))) throw new InvalidDataException();
                result.Add(new(row.Id, row.Revision, profile, row.Browser, row.SignIn));
            }
            return result;
        }
        catch (FileNotFoundException) { return []; }
        catch (Exception ex) when (ex is CryptographicException or JsonException or DataverseException or ArgumentException)
        { throw new InvalidDataException("The saved environment list could not be opened."); }
    }

    private void Write(List<SavedTarget> items)
    {
        var data = new Contents(1, items.Select(t => new Row(t.Id, t.Revision,
            EnvironmentStore.Settings.From(t.Profile), t.Browser, t.SignIn)).ToArray());
        var clear = JsonSerializer.SerializeToUtf8Bytes(data, Json);
        byte[] bytes;
        try { bytes = ProtectedData.Protect(clear, Purpose, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        if (bytes.Length > MaxFileSize) throw new InvalidDataException();
        var stage = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = File.Open(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                output.Write(bytes);
                output.Flush(flushToDisk: true);
            }
            File.Move(stage, FilePath, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    internal List<SavedTarget> List()
    {
        using var gate = Enter();
        return Read();
    }

    internal static InvalidOperationException Changed() =>
        new("This saved environment changed. Refresh the list and try again.");

    internal SavedTarget Get(Guid id) => List().Find(t => t.Id == id) ?? throw Changed();

    // Setup can start before the user chooses an organization or client. Keep
    // revisions for the eventual match without retaining any sign-in payloads.
    internal IReadOnlyList<SavedTarget> CaptureForSetup() =>
        List().Select(row => row with { SignIn = null }).ToArray();

    // Most recently verified first. A stale sign-in cannot recreate a target removed
    // by another app, restore forgotten credentials, or undo an access-level change.
    internal SavedTarget Save(DesktopProfile target, bool browser, byte[]? signIn,
        Guid? id = null, Guid? revision = null)
    {
        if (EnvironmentStore.Validate(EnvironmentStore.Settings.From(target)) != target ||
            browser && target.ApplicationId != Guid.Empty || signIn is { Length: 0 })
            throw new InvalidDataException();
        using var gate = Enter();
        var items = Read();
        var previous = items.Find(e => e.Matches(target));
        // A new entry must still be absent. Never turn an addition into an
        // update, or recreate a previously observed entry after removal.
        if (previous?.Id != id || previous?.Revision != revision)
            throw Changed();
        // Keep the cached sign-in paired with the MSAL mode that created it.
        // Using the other sign-in window once does not replace a saved account.
        if (signIn == null && previous?.SignIn != null) browser = previous.Browser;
        if (previous != null) items.Remove(previous);
        var changed = previous == null || target != previous.Profile || browser != previous.Browser || signIn != null;
        var saved = new SavedTarget(previous?.Id ?? Guid.NewGuid(), changed ? Guid.NewGuid() : previous!.Revision,
            target, browser, signIn ?? previous?.SignIn);
        items.Insert(0, saved);
        Write(items);
        return saved;
    }

    // Credential refresh changes a revision without changing the account.
    // Check the latest protected caller under the same lock as the write.
    internal SavedTarget? SignOutMicrosoft(SavedTarget selected, Guid caller)
    {
        using var gate = Enter();
        var items = Read();
        var index = items.FindIndex(t => t.Id == selected.Id && t.Matches(selected.Profile));
        if (index < 0) return items.FirstOrDefault();
        var current = items[index];
        if (current.SignIn == null || SavedSignIn.MicrosoftCaller(current) != caller) return current;
        items[index] = current with { SignIn = null, Revision = Guid.NewGuid() };
        Write(items);
        return items[index];
    }

    internal SavedTarget? Remove(Guid id, bool forgetOnly)
    {
        using var gate = Enter();
        var items = Read();
        var index = items.FindIndex(t => t.Id == id);
        if (index < 0) throw Changed();
        if (forgetOnly)
            items[index] = items[index] with { SignIn = null, Revision = Guid.NewGuid() };
        else items.RemoveAt(index);
        Write(items);
        return forgetOnly ? items[index] : items.FirstOrDefault();
    }

    // Import all previous release slots in one operation before removal is enabled.
    // A later launch of a different host must not resurrect a forgotten connection.
    internal SavedTarget? Import(string local, bool shared)
    {
        using var gate = Enter();
        var items = Read();
        if (File.Exists(FilePath)) return items.FirstOrDefault();
        var paths = new List<string> { local };
        if (shared)
        {
            var root = Directory.GetParent(Path.GetFullPath(directory))!.FullName;
            foreach (var host in new[] { "WPF", "Avalonia", "Electron" })
                paths.Add(Path.Combine(root, host, "interactive"));
        }

        var migrated = new List<EnvironmentStore>();
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var legacy = new EnvironmentStore(path);
            if (legacy.Load() is not { } target) continue;
            migrated.Add(legacy);
            if (items.Any(t => t.Matches(target))) continue;
            byte[]? signIn = null;
            var slot = new CredentialStore(path, target.StorageKey, selfService: true);
            if (target.ApplicationId != Guid.Empty && slot.Exists)
            {
                try
                {
                    using var credential = slot.Read();
                    signIn = SavedSignIn.Protect(target, credential.ExpectedUser!.Value, credential.Value, credential.Kind);
                }
                catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
                { /* A damaged credential must be entered again. Keep the verified public settings. */ }
            }
            items.Add(new(Guid.NewGuid(), Guid.NewGuid(), target, false, signIn));
        }
        if (migrated.Count != 0)
        {
            Write(items);
            foreach (var legacy in migrated) legacy.Remove();
        }
        return items.FirstOrDefault();
    }
}
