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
    public async Task OnlyVerifiedPublicFieldsSurviveRestart()
    {
        using var input = ConnectionInput.Parse($"Url={target.Origin};ClientId={target.ApplicationId};" +
            $"TenantId={target.TenantId};OrganizationId={target.OrganizationId};ClientSecret=credential-marker",
            null, null, "Development", "Detail", true);
        var resolved = await DesktopIdentity.ResolveAsync(input, default);
        Assert.Equal(target, resolved);
        var store = new EnvironmentStore(directory);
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
        Assert.Equal(target, store.Load());
        var json = File.ReadAllText(store.FilePath);
        Assert.DoesNotContain("marker", json);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(7, doc.RootElement.EnumerateObject().Count());
        Assert.Single(Directory.GetFiles(directory, "*", SearchOption.AllDirectories));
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
        Assert.Equal(hasSaved ? target : null, new EnvironmentStore(directory).Load());
        Assert.Equal(hasSaved ? "Detail" : "Metadata", identity.AccessLevel);
    }

    private CredentialStore Remember()
    {
        new EnvironmentStore(directory).Replace(null, target);
        var store = new CredentialStore(directory, target.StorageKey, selfService: true);
        using var credential = DesktopCredential.Secret("unit-test-marker");
        store.Save(credential, Guid.NewGuid());
        return store;
    }

    [Fact]
    public void ReplacingAnApplicationRetiresOnlyItsSelfServiceCredential()
    {
        var credential = Remember();
        var managed = new CredentialStore(directory, target.StorageKey);
        using var synthetic = DesktopCredential.Secret("unit-test-marker");
        managed.Save(synthetic, Guid.NewGuid());
        using var identity = new DesktopIdentity(directory);
        Assert.True(identity.Remembered);
        identity.Accept(Verified(target with { AccessLevel = "Metadata" }));
        Assert.True(identity.Remembered);
        identity.Accept(Verified(target with { ApplicationId = Guid.NewGuid() }));
        Assert.False(credential.Exists);
        Assert.False(identity.Remembered);
        Assert.True(managed.Exists);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LockedFilesPreserveThePreviousEnvironmentAndProtectedEntry(bool lockCredential)
    {
        var credential = Remember();
        var store = new EnvironmentStore(directory);
        using var identity = new DesktopIdentity(directory);
        using (File.OpenRead(lockCredential ? credential.FilePath : store.FilePath))
            Assert.ThrowsAny<IOException>(() => identity.Accept(Verified(target with { OrganizationId = Guid.NewGuid() })));
        Assert.Equal(target, store.Load());
        Assert.True(identity.Remembered);
        using var saved = credential.Read();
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
}
