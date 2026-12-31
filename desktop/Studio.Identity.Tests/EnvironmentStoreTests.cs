using System.Text.Json;
using Studio.Dataverse;
using Xunit;

namespace Studio.Identity.Tests;

public sealed class EnvironmentStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(AppContext.BaseDirectory, "connection-" + Guid.NewGuid().ToString("N"));
    private readonly DesktopProfile target = new(new("https://studioexample.crm.dynamics.com"),
        Guid.NewGuid(), Guid.NewGuid(), Guid.Empty, Guid.NewGuid()) { AccessLevel = "Detail", DisplayName = "Development" };

    public void Dispose()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, true);
    }

    private static LiveAccess Verified(DesktopProfile profile, bool save = true)
    {
        var environment = new DataverseEnvironment(profile.TenantId, profile.OrganizationId, null,
            "Example", profile.Origin, new("https://studioexample.api.crm.dynamics.com"));
        return new(new(environment, Guid.NewGuid(), "unknown"), "token-marker", "account-marker",
            DateTimeOffset.UtcNow.AddMinutes(10), profile.ApplicationId != Guid.Empty)
            { NextProfile = profile, SaveEnvironment = save };
    }

    [Fact]
    public void SuggestionUsesOnlyAnExplicitOrUnambiguousPublicClient()
    {
        var catalog = new EnvironmentCatalog(directory);
        Assert.Null(catalog.SuggestPublicClient());
        catalog.Save(target, false, null);
        Assert.Null(catalog.SuggestPublicClient());
        var client = Guid.NewGuid();
        var guest = target with { PublicClientId = client, ApplicationId = Guid.Empty };
        catalog.Save(guest, true, null);
        catalog.Save(guest with { TenantId = Guid.NewGuid() }, false, null);
        Assert.Equal(client.ToString("D"), catalog.SuggestPublicClient());
        catalog.Save(guest with { PublicClientId = Guid.NewGuid() }, false, null);
        Assert.Null(catalog.SuggestPublicClient());
        var file = Path.Combine(directory, "public-client-id.txt");
        File.WriteAllText(file, client.ToString("D"));
        Assert.Equal(client.ToString("D"), catalog.SuggestPublicClient());
        foreach (var bad in new[] { Guid.Empty.ToString(), "invalid", new string('a', 129) })
        {
            File.WriteAllText(file, bad);
            Assert.Null(catalog.SuggestPublicClient());
        }
    }

    [Fact]
    public void RediscoveryKeepsTheOriginalSignInMethodUnlessTheUserReplacesIt()
    {
        var catalog = new EnvironmentCatalog(directory);
        var microsoft = target with { PublicClientId = Guid.NewGuid(), ApplicationId = Guid.Empty };
        var original = catalog.Save(microsoft, false, [1, 2]);
        var updated = catalog.Save(microsoft with { AccessLevel = "Metadata" }, true, null, original.Id, original.Revision);
        Assert.Equal(original.Id, updated.Id);
        Assert.False(updated.Browser);
        Assert.Equal(original.SignIn, updated.SignIn);
        Assert.Equal("Metadata", catalog.Get(updated.Id).Profile.AccessLevel);
        var replaced = catalog.Save(microsoft, true, [3, 4], updated.Id, updated.Revision);
        Assert.Equal(original.Id, replaced.Id);
        Assert.True(replaced.Browser);
        Assert.Equal(new byte[] { 3, 4 }, replaced.SignIn);
        Assert.True(catalog.Save(microsoft, false, null, replaced.Id, replaced.Revision).Browser);
    }

    [Fact]
    public void UnmaskedIsOnlyActiveInTheConfirmingSessionAndNeverWrittenToTheCatalog()
    {
        using var identity = new DesktopIdentity(directory);
        var original = target with { AccessLevel = "Unmasked" };
        var catalog = new EnvironmentCatalog(directory);
        Assert.Throws<InvalidDataException>(() => catalog.Save(original, false, null));
        identity.Accept(Verified(original));
        Assert.Equal("Unmasked", identity.AccessLevel);
        Assert.Equal("Detail", Assert.Single(identity.Environments).AccessLevel);
        Assert.Equal("Detail", Assert.Single(catalog.List()).Profile.AccessLevel);
        using var secondHost = new DesktopIdentity(directory);
        Assert.Equal("Detail", secondHost.AccessLevel);
        identity.EndSession();
        Assert.Equal("Detail", identity.AccessLevel);
        identity.Accept(Verified(original, false));
        Assert.True(identity.TemporaryEnvironment);
        Assert.Equal("Unmasked", identity.AccessLevel);
        identity.MaskDetails();
        Assert.Equal("Detail", identity.AccessLevel);
        Assert.True(identity.TemporaryEnvironment);
        identity.Accept(Verified(original, false));
        identity.SignOut();
        Assert.Equal("Detail", identity.AccessLevel);
        Assert.False(identity.TemporaryEnvironment);
    }

    [Fact]
    public async Task NativeDeadlineDiffersFromCancellationAndReleasesTheConnectionSlot()
    {
        using var identity = new DesktopIdentity(directory);
        await Assert.ThrowsAsync<TimeoutException>(() => identity.RunAsync(
            async token => { await Task.Delay(Timeout.Infinite, token); return false; },
            default, TimeSpan.FromMilliseconds(50)).WaitAsync(TimeSpan.FromSeconds(5)));
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => identity.RunAsync(
            token => { cancel.Cancel(); return Task.FromResult(true); }, cancel.Token));
        Assert.True(await identity.RunAsync(_ => Task.FromResult(true), default));
    }

    [Fact]
    public async Task OnlyVerifiedPublicFieldsSurviveRestart()
    {
        using var input = ConnectionInput.Parse($"Url={target.Origin};ClientId={target.ApplicationId};" +
            $"TenantId={target.TenantId};OrganizationId={target.OrganizationId};ClientSecret=credential-marker",
            null, null, "Development", "Detail", true);
        var resolved = await DesktopIdentity.ResolveAsync(input, default);
        Assert.Equal(target, resolved);
        var store = new EnvironmentCatalog(directory);
        using (var identity = new DesktopIdentity(directory))
        {
            var verified = Verified(resolved);
            Assert.Throws<InvalidOperationException>(() => identity.Accept(verified with { Expires = DateTimeOffset.UtcNow }));
            Assert.Throws<InvalidOperationException>(() => identity.Accept(verified with
                { NextProfile = resolved with { OrganizationId = Guid.NewGuid() } }));
            Assert.False(identity.SavedEnvironment);
            identity.Accept(verified);
            Assert.True(identity.SavedEnvironment);
            Assert.False(identity.Remembered);
        }
        var row = Assert.Single(store.List());
        Assert.Equal(target, row.Profile);
        Assert.Null(row.SignIn);
        var disk = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(store.FilePath));
        Assert.DoesNotContain("marker", disk);
        Assert.DoesNotContain(target.Origin.Host, disk);
        Assert.False(File.Exists(new EnvironmentStore(directory).FilePath));
        using var again = new DesktopIdentity(directory);
        Assert.True(again.CanUseApplication);
        Assert.False(again.CanSignIn);
        Assert.Equal("Development", again.EnvironmentName);
        Assert.Equal("Detail", again.AccessLevel);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TemporaryMicrosoftAccessRevertsOnSignOut(bool hasSaved)
    {
        using var identity = new DesktopIdentity(directory);
        if (hasSaved) identity.Accept(Verified(target));
        using var input = ConnectionInput.Parse($"AuthType=OAuth;Url={target.Origin};TenantId={target.TenantId}",
            Guid.NewGuid().ToString(), null, "Guest", "Classify", false);
        var profile = await DesktopIdentity.ResolveAsync(input, default);
        Assert.Equal(Guid.Empty, profile.ApplicationId);
        Assert.Equal(Guid.Empty, profile.OrganizationId);
        identity.Accept(Verified(profile with { OrganizationId = Guid.NewGuid() }, false));
        Assert.True(identity.TemporaryEnvironment);
        Assert.Equal("Classify", identity.AccessLevel);
        Assert.True(identity.CanSignIn);
        Assert.Equal(hasSaved, identity.SavedEnvironment);
        identity.SignOut();
        Assert.False(identity.CanSignIn);
        Assert.False(identity.TemporaryEnvironment);
        Assert.Equal(hasSaved, identity.CanUseApplication);
        Assert.Equal(hasSaved ? target : null, new EnvironmentCatalog(directory).List().SingleOrDefault()?.Profile);
        Assert.Equal(hasSaved ? "Detail" : "Metadata", identity.AccessLevel);
    }

    private CredentialStore Remember()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(new EnvironmentStore(directory).FilePath,
            JsonSerializer.Serialize(EnvironmentStore.Settings.From(target)));
        var store = new CredentialStore(directory, target.StorageKey, selfService: true);
        using var credential = DesktopCredential.Secret("unit-test-marker");
        store.Save(credential, Guid.NewGuid());
        return store;
    }

    [Fact]
    public void AddingAnApplicationPreservesTheMigratedCredentialAndManagedSlot()
    {
        var credential = Remember();
        var managed = new CredentialStore(directory, target.StorageKey);
        using var synthetic = DesktopCredential.Secret("unit-test-marker");
        managed.Save(synthetic, Guid.NewGuid());
        using var identity = new DesktopIdentity(directory);
        Assert.True(identity.Remembered);
        var imported = Assert.Single(new EnvironmentCatalog(directory).List());
        identity.Accept(Verified(target with { AccessLevel = "Metadata" }) with
            { SavedId = imported.Id, Revision = imported.Revision });
        Assert.True(identity.Remembered);
        identity.Accept(Verified(target with { ApplicationId = Guid.NewGuid() }));
        Assert.False(credential.Exists);
        Assert.False(identity.Remembered);
        Assert.True(managed.Exists);
        var entries = new EnvironmentCatalog(directory).List();
        Assert.Equal(2, entries.Count);
        var original = entries.Single(e => e.Profile.ApplicationId == target.ApplicationId);
        Assert.Equal("Metadata", original.Profile.AccessLevel);
        using var restored = SavedSignIn.Application(original);
        Assert.Equal(synthetic.Value, restored.Value);
    }

    [Fact]
    public void LockedCatalogPreservesThePreviousEnvironmentAndProtectedEntry()
    {
        Remember();
        var store = new EnvironmentCatalog(directory);
        using var identity = new DesktopIdentity(directory);
        using (File.OpenRead(store.FilePath))
        {
            var error = Record.Exception(() => identity.Accept(Verified(target with { OrganizationId = Guid.NewGuid() })));
            Assert.True(error is IOException or UnauthorizedAccessException);
        }
        var previous = Assert.Single(store.List());
        Assert.Equal(target, previous.Profile);
        Assert.True(identity.Remembered);
        using var saved = SavedSignIn.Application(previous);
        Assert.NotNull(saved.ExpectedUser);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\"TenantId\":\"00000000-0000-0000-0000-000000000001\",")]
    [InlineData("\"ClientSecret\":\"unexpected\",")]
    [InlineData(null)]
    public void RemovalWorksEvenIfSettingsAreDamaged(string? injected)
    {
        var credential = Remember();
        var store = new EnvironmentStore(directory);
        if (injected != null)
            File.WriteAllText(store.FilePath, injected.Length == 0 ? "" : File.ReadAllText(store.FilePath).Insert(1, injected));
        using var identity = new DesktopIdentity(directory);
        Assert.Equal(injected == null, identity.LiveConfigured);
        Assert.True(identity.SavedEnvironment);
        identity.RemoveEnvironment();
        Assert.False(credential.Exists);
        Assert.False(identity.LiveConfigured);
        Assert.False(identity.SavedEnvironment);
    }

    [Fact]
    public void NormalLaunchNeverImportsLegacyMicrosoftSettings()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "microsoft.json"), JsonSerializer.Serialize(new
        {
            Origin = target.Origin.AbsoluteUri, target.TenantId, target.OrganizationId, PublicClientId = Guid.NewGuid()
        }));
        using var normal = new DesktopIdentity(directory, false);
        Assert.False(normal.LiveConfigured);
        using var local = new DesktopIdentity(directory, true);
#if DEBUG
        Assert.True(local.CanSignIn);
#else
        Assert.False(local.LiveConfigured);
#endif
    }

    [Fact]
    public void AllHostsCanSwitchAndForgetIndependentlyWithoutSharingTheirActiveSession()
    {
        var shared = Path.Combine(directory, "shared");
        var store = new EnvironmentCatalog(shared);
        DesktopIdentity Host(string host) => new(Path.Combine(directory, host), false, shared);
        using var wpf = Host("WPF");
        using var avalonia = Host("Avalonia");
        using var electron = Host("Electron");
        var app = Verified(target);
        using var secret = DesktopCredential.Secret("application-marker");
        wpf.Accept(app with { ProtectedSignIn = SavedSignIn.Protect(target, app.Target.UserId, secret.Value, secret.Kind) });
        var first = Assert.Single(wpf.Environments);
        Assert.True(first.Remembered);
        Assert.True(first.Application);
        Assert.Equal(first, Assert.Single(electron.Environments));

        var guest = target with
        {
            TenantId = Guid.NewGuid(), OrganizationId = Guid.NewGuid(), Origin = new("https://region.crm4.dynamics.com"),
            ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid(), AccessLevel = "Classify"
        };
        var user = Verified(guest);
        var cache = "test-msal-cache"u8.ToArray();
        avalonia.Accept(user with { ProtectedSignIn = SavedSignIn.Protect(guest, user.Target.UserId, cache), Browser = true });
        var second = avalonia.Environments.Single(e => !e.Application);
        Assert.True(second.Browser);
        Assert.True(second.Remembered);
        Assert.Equal(first.Id, wpf.SelectedEnvironmentId);
        Assert.Equal(second.Id, avalonia.SelectedEnvironmentId);
        Assert.Equal(2, electron.Environments.Count);
        Assert.Equal("Detail", wpf.AccessLevel);
        Assert.Equal("Classify", avalonia.AccessLevel);
        Assert.NotEqual(first.Id, second.Id);
        var sharedTarget = store.Get(second.Id);
        Assert.Equal(cache, SavedSignIn.Cache(sharedTarget, out var expected));
        Assert.Equal(user.Target.UserId, expected);
        electron.Accept(user with { SavedId = second.Id, Revision = sharedTarget.Revision, Browser = true });
        Assert.Equal(second.Id, electron.SelectedEnvironmentId);
        Assert.Equal("Classify", electron.AccessLevel);
        var before = store.Get(first.Id);
        using var restored = SavedSignIn.Application(before);
        Assert.Equal(app.Target.UserId, restored.ExpectedUser);
        Assert.Equal(secret.Value, restored.Value);
        electron.Accept(app with { SavedId = first.Id, Revision = before.Revision });
        Assert.Equal(first.Id, electron.SelectedEnvironmentId);
        Assert.True(electron.Remembered);
        electron.Forget(second.Id);
        Assert.Null(store.Get(second.Id).SignIn);
        Assert.True(electron.Remembered);
        electron.RemoveEnvironment(second.Id);
        Assert.Equal(first, Assert.Single(electron.Environments));
        Assert.Equal(first.Id, electron.SelectedEnvironmentId);
        Assert.Equal(first.Id, wpf.SelectedEnvironmentId);
        electron.SignOut();
        Assert.True(electron.Remembered);
        using var reopened = Host("Electron");
        Assert.Equal(first, Assert.Single(reopened.Environments));
        reopened.RemoveEnvironment(first.Id);
        Assert.Empty(reopened.Environments);
        Assert.False(reopened.LiveConfigured);
    }

    [Fact]
    public void SignOutClearsOnlyTheSelectedMicrosoftCacheAndExpiryPreservesIt()
    {
        using var identity = new DesktopIdentity(directory);
        var first = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var second = first with { PublicClientId = Guid.NewGuid() };
        identity.Accept(Microsoft(first, Guid.NewGuid()));
        var user = Guid.NewGuid();
        identity.Accept(Microsoft(second, user));
        identity.EndSession();
        Assert.All(identity.Environments, e => Assert.True(e.Remembered));
        var entry = new EnvironmentCatalog(directory).List().Single(e => e.Profile == second);
        identity.Accept(Microsoft(second, user, entry, remember: false));
        identity.SignOut();
        Assert.False(identity.Environments.Single(e => e.ClientId == second.PublicClientId).Remembered);
        Assert.True(identity.Environments.Single(e => e.ClientId == first.PublicClientId).Remembered);
    }

    private static LiveAccess Microsoft(DesktopProfile profile, Guid user, SavedTarget? entry = null, bool remember = true)
    {
        var access = Verified(profile);
        return access with
        {
            Target = access.Target with { UserId = user },
            SavedId = entry?.Id, Revision = entry?.Revision,
            ProtectedSignIn = remember ? SavedSignIn.Protect(profile, user, [1, 2, 3]) : null
        };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SignOutChecksTheLatestSavedCallerAcrossHosts(bool sameCaller)
    {
        var profile = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var catalog = new EnvironmentCatalog(directory);
        using var first = new DesktopIdentity(directory);
        var user = Guid.NewGuid();
        first.Accept(Microsoft(profile, user));
        var initial = Assert.Single(catalog.List());
        using var second = new DesktopIdentity(directory);
        second.Accept(Microsoft(profile with { AccessLevel = "Metadata" },
            sameCaller ? user : Guid.NewGuid(), initial));
        var refreshed = catalog.Get(initial.Id);
        Assert.NotEqual(initial.Revision, refreshed.Revision);
        first.SignOut();
        var current = Assert.Single(catalog.List());
        Assert.Equal("Metadata", current.Profile.AccessLevel);
        if (sameCaller) Assert.Null(current.SignIn);
        else Assert.Equal(refreshed.SignIn, current.SignIn);
        Assert.Equal("Metadata", second.AccessLevel);
    }

    [Fact]
    public void SigningOutOfAnAlternateAccountPreservesTheOriginalSavedCaller()
    {
        var profile = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var catalog = new EnvironmentCatalog(directory);
        using var identity = new DesktopIdentity(directory);
        identity.Accept(Microsoft(profile, Guid.NewGuid()));
        var initial = Assert.Single(catalog.List());
        identity.Accept(Microsoft(profile, Guid.NewGuid(), initial, remember: false));
        identity.SignOut();
        Assert.Equal(initial.SignIn, Assert.Single(catalog.List()).SignIn);
    }

    [Fact]
    public void UnreadableMicrosoftSignInFailsCleanupButEndsTheLocalSession()
    {
        var profile = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var catalog = new EnvironmentCatalog(directory);
        using var identity = new DesktopIdentity(directory);
        identity.Accept(Microsoft(profile with { AccessLevel = "Unmasked" }, Guid.NewGuid()));
        var before = Assert.Single(catalog.List());
        var damaged = catalog.Save(profile, false, [1], before.Id, before.Revision);
        Assert.Throws<InvalidOperationException>(identity.SignOut);
        Assert.Equal("Detail", identity.AccessLevel);
        Assert.Equal(damaged.SignIn, Assert.Single(catalog.List()).SignIn);
        identity.SignOut();
    }

    [Fact]
    public void ASetupExpectingNoPreviousEntryCannotReplaceAConcurrentAddition()
    {
        var profile = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var catalog = new EnvironmentCatalog(directory);
        using var first = new DesktopIdentity(directory);
        using var second = new DesktopIdentity(directory);
        var pending = Microsoft(profile, Guid.NewGuid());
        second.Accept(Microsoft(profile with { AccessLevel = "Metadata" }, Guid.NewGuid()));
        var existing = Assert.Single(catalog.List());
        Assert.Throws<InvalidOperationException>(() => first.Accept(pending));
        var current = Assert.Single(catalog.List());
        Assert.Equal(existing.Revision, current.Revision);
        Assert.Equal(existing.SignIn, current.SignIn);
        Assert.Equal("Metadata", current.Profile.AccessLevel);
    }

    [Theory]
    [InlineData("remove")]
    [InlineData("forget")]
    [InlineData("replace")]
    [InlineData("downgrade")]
    [InlineData("recreate")]
    public void PendingRediscoveryRejectsConflictingChangesToTheVerifiedTarget(string change)
    {
        var profile = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var catalog = new EnvironmentCatalog(directory);
        using var first = new DesktopIdentity(directory);
        using var second = new DesktopIdentity(directory);
        first.Accept(Verified(target));
        var active = first.SelectedEnvironmentId;
        second.Accept(Microsoft(profile, Guid.NewGuid()));
        var snapshot = catalog.CaptureForSetup();
        Assert.All(snapshot, e => Assert.Null(e.SignIn));
        var entry = snapshot.Single(e => e.Matches(profile));
        switch (change)
        {
            case "remove": second.RemoveEnvironment(entry.Id); break;
            case "forget": second.Forget(entry.Id); break;
            case "replace": second.Accept(Microsoft(profile, Guid.NewGuid(), entry)); break;
            case "downgrade":
                second.Accept(Microsoft(profile with { AccessLevel = "Metadata" }, Guid.NewGuid(), entry, false));
                break;
            case "recreate":
                second.RemoveEnvironment(entry.Id);
                second.Accept(Microsoft(profile, Guid.NewGuid()));
                break;
        }
        var latest = File.ReadAllBytes(catalog.FilePath);
        var delayed = Microsoft(profile, Guid.NewGuid(), entry);
        Assert.Throws<InvalidOperationException>(() => first.Accept(delayed));
        Assert.Equal(latest, File.ReadAllBytes(catalog.FilePath));
        Assert.Equal(active, first.SelectedEnvironmentId);
        Assert.True(first.CanUseApplication);
    }

    [Fact]
    public void SetupSnapshotPermitsUnrelatedCatalogChanges()
    {
        var profile = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var catalog = new EnvironmentCatalog(directory);
        using var first = new DesktopIdentity(directory);
        first.Accept(Microsoft(profile, Guid.NewGuid()));
        var entry = Assert.Single(catalog.CaptureForSetup());
        var unrelated = catalog.Save(profile with { TenantId = Guid.NewGuid() }, false, null);
        first.Accept(Microsoft(profile with { DisplayName = "Renamed" }, Guid.NewGuid(), entry));
        Assert.Equal("Renamed", catalog.Get(entry.Id).Profile.DisplayName);
        Assert.Equal(unrelated.Revision, catalog.Get(unrelated.Id).Revision);
    }

    [Fact]
    public void CredentialCannotCrossTenantOrganizationOriginOrApplication()
    {
        var id = Guid.NewGuid();
        var saved = SavedSignIn.Protect(target, id, [1, 2, 3], CredentialKind.Secret);
        var row = new SavedTarget(Guid.NewGuid(), Guid.NewGuid(), target, false, saved);
        foreach (var wrong in new[] { target with { TenantId = Guid.NewGuid() },
            target with { OrganizationId = Guid.NewGuid() }, target with { ApplicationId = Guid.NewGuid() },
            target with { Origin = new("https://other.crm.dynamics.com") } })
            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() =>
                SavedSignIn.Application(row with { Profile = wrong }));
        var microsoft = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        var cache = row with { Profile = microsoft, SignIn = SavedSignIn.Protect(microsoft, id, [1, 2, 3]) };
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => SavedSignIn.Cache(
            cache with { Profile = microsoft with { PublicClientId = Guid.NewGuid() } }, out _));
        Assert.Throws<InvalidDataException>(() => SavedSignIn.Application(cache));
        Assert.Throws<InvalidDataException>(() => SavedSignIn.Cache(row, out _));
    }

    [Fact]
    public void LateCompletionCannotRestoreAForgottenOrRemovedSignIn()
    {
        var store = new EnvironmentCatalog(directory);
        var entry = store.Save(target, false, SavedSignIn.Protect(target, Guid.NewGuid(), [1], CredentialKind.Secret));
        using var identity = new DesktopIdentity(directory);
        var previous = target with { ApplicationId = Guid.NewGuid() };
        identity.Accept(Verified(previous));
        var late = Verified(target) with { SavedId = entry.Id, Revision = entry.Revision, ProtectedSignIn = entry.SignIn };
        store.Remove(entry.Id, true);
        Assert.Throws<InvalidOperationException>(() => identity.Accept(late));
        Assert.Null(store.Get(entry.Id).SignIn);
        store.Remove(entry.Id, false);
        Assert.Throws<InvalidOperationException>(() => identity.Accept(late));
        var only = Assert.Single(identity.Environments);
        Assert.Equal(previous.ApplicationId, only.ClientId);
        Assert.Equal(only.Id, identity.SelectedEnvironmentId);
    }

    [Fact]
    public void ConcurrentHostChangesAreMergedAndCorruptFilesAreNeverOverwritten()
    {
        var store = new EnvironmentCatalog(directory);
        Parallel.For(0, 8, _ =>
            new EnvironmentCatalog(directory).Save(target with { ApplicationId = Guid.NewGuid() }, false, null));
        Assert.Equal(8, store.List().Count);
        var corrupt = "unreadable"u8.ToArray();
        File.WriteAllBytes(store.FilePath, corrupt);
        using var identity = new DesktopIdentity(directory);
        Assert.Empty(identity.Environments);
        Assert.Throws<InvalidDataException>(() => identity.Accept(Verified(target)));
        identity.Accept(Verified(target, false));
        Assert.True(identity.TemporaryEnvironment);
        Assert.Equal(corrupt, File.ReadAllBytes(store.FilePath));
    }

    [Fact]
    public void FirstLaunchUpgradesReleaseHostsTogetherWithoutRevivingDeletedEntries()
    {
        var shared = Path.Combine(directory, "shared");
        var personal = target with { ApplicationId = Guid.Empty, PublicClientId = Guid.NewGuid() };
        string Local(string name) => Path.Combine(directory, name, "interactive");
        void CreateSlot(string name, DesktopProfile profile)
        {
            Directory.CreateDirectory(Local(name));
            File.WriteAllText(new EnvironmentStore(Local(name)).FilePath,
                JsonSerializer.Serialize(EnvironmentStore.Settings.From(profile)));
        }
        CreateSlot("WPF", target);
        CreateSlot("Avalonia", personal);
        CreateSlot("Electron", target);
        using (var app = new DesktopIdentity(Local("WPF"), false, shared))
        {
            Assert.Equal(2, app.Environments.Count);
            app.RemoveEnvironment(app.Environments.Single(e => e.Application).Id);
        }
        foreach (var host in new[] { "WPF", "Avalonia", "Electron" })
            Assert.False(File.Exists(new EnvironmentStore(Local(host)).FilePath));
        CreateSlot("Electron", target);
        using var electron = new DesktopIdentity(Local("Electron"), false, shared);
        Assert.Equal(personal.PublicClientId, Assert.Single(electron.Environments).ClientId);
    }

    [Fact]
    public void ProtectedSignInAndSavedTargetAreExcludedFromLiveAccessSerialization()
    {
        var access = Verified(target) with { SavedId = Guid.NewGuid(), Revision = Guid.NewGuid(),
            ProtectedSignIn = "cache-marker"u8.ToArray() };
        var json = JsonSerializer.Serialize(access);
        Assert.DoesNotContain(nameof(LiveAccess.ProtectedSignIn), json);
        Assert.DoesNotContain(nameof(LiveAccess.NextProfile), json);
        Assert.DoesNotContain(Convert.ToBase64String(access.ProtectedSignIn), json);
    }
}
