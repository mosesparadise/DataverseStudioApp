using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

/// <summary>Feature 005. Real transactions and per-purpose protection, no cloud credentials or live endpoints.</summary>
public sealed class ApplicationStoreTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("studio-applications-");
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private readonly Identity admin = new(Guid.NewGuid(), Guid.NewGuid(), "Admin");
    private readonly Identity person = new(Guid.NewGuid(), Guid.NewGuid(), "Same display name");
    private readonly Identity lead = new(Guid.NewGuid(), Guid.NewGuid(), "Same display name");
    private readonly Guid client = Guid.NewGuid();
    private readonly VerifiedEnvironment verified = new(new DataverseEnvironment(Guid.NewGuid(), Guid.NewGuid(),
        "dev", "Synthetic organization", new Uri("https://example.crm.dynamics.com"),
        new Uri("https://example.api.crm.dynamics.com")), Guid.NewGuid(), "unknown");
    private static readonly ApplicationCredential Secret = new("secret", Secret: "synthetic-nonpersistent-value");
    private Guid Tenant => verified.Environment.TenantId;
    private Guid Org => verified.Environment.OrganizationId;
    private IConfiguration Config(string origin = "https://localhost:7243", string? vault = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Studio:Applications:Directory"] = directory.FullName,
            ["Studio:Origin"] = origin,
            ["Studio:Applications:VaultUri"] = vault
        }).Build();

    private ApplicationStore Store(string origin = "https://localhost:7243") => new(protection, Config(origin));
    private ApplicationStore Hosted(IApplicationVault vault) =>
        new(protection, Config("https://studio.example.org"), vault);

    public void Dispose() => directory.Delete(recursive: true);

    private ApplicationChange Command(string operation, long revision, Identity subject,
        string? level = null, Guid? app = null) =>
        new(operation, revision, app ?? client, subject.TenantId, subject.ObjectId, level);

    private void Denied(Action action) => Assert.Equal(403, Assert.Throws<StudioError>(action).Status);

    [Fact]
    public async Task SP05_private_credentials_are_bound_to_owner_target_and_version()
    {
        using var store = Store();
        var id = await store.SaveAsync(person, verified, client, "App", Secret, false, 0, default);
        var listing = Assert.Single(store.List(person));
        Assert.Equal(id, listing.Id);
        Assert.False(listing.Shared);
        Assert.True(store.IsCurrent(person, id, listing.Revision));
        foreach (var other in new[] { lead, person with { TenantId = lead.TenantId } })
        {
            Assert.Empty(store.List(other));
            Assert.False(store.IsCurrent(other, id, listing.Revision));
            await Assert.ThrowsAsync<StudioError>(() => store.ResolveAsync(other, id, default));
            await Assert.ThrowsAsync<StudioError>(() => store.ForgetAsync(other, id, default));
        }
        using var second = Store();
        Assert.Equal(Secret.Secret, (await second.ResolveAsync(person, id, default)).Secret);
        await store.ForgetEnvironmentAsync(person, Tenant, Guid.NewGuid(), default);
        Assert.Single(store.List(person));
        await store.ForgetAsync(person, id, default);
        Assert.Empty(second.List(person));
        await Assert.ThrowsAsync<StudioError>(() => second.ResolveAsync(person, id, default));
        foreach (var file in directory.EnumerateFiles("*", SearchOption.AllDirectories))
            Assert.DoesNotContain(Secret.Secret!, Encoding.UTF8.GetString(File.ReadAllBytes(file.FullName)));
    }

    [Fact]
    public async Task SP05_hosted_saves_fail_closed_when_no_vault_is_configured()
    {
        ApplicationStore.Provision(directory.FullName);
        using var store = Store("https://studio.example.org");
        var ex = await Assert.ThrowsAsync<StudioError>(() =>
            store.SaveAsync(person, verified, client, "App", Secret, false, 0, default));
        Assert.Equal(503, ex.Status);
        Assert.Empty(store.List(person));
    }

    [Theory]
    [InlineData("Production", "https://localhost:7243")]
    [InlineData("Development", "https://studio.example.org")]
    public void SP09_hosted_policy_requires_provisioning_and_survives_a_restart(string environment, string origin)
    {
        ApplicationStore Start() => new(protection, Config(origin), new TestHost { EnvironmentName = environment });
        using (var missing = Start())
        {
            Assert.Equal(503, Assert.Throws<StudioError>(() => missing.Check(person, Tenant, Org, client, false)).Status);
            Assert.Empty(directory.EnumerateFileSystemInfos());
        }
        Assert.Throws<InvalidOperationException>(() => ApplicationStore.Provision(null));
        Assert.Throws<InvalidOperationException>(() => ApplicationStore.Provision("."));
        ApplicationStore.Provision(directory.FullName);
        using (var first = Start())
            first.Change(admin, Tenant, Org, true, new("policy", 0, AssignedOnly: true));
        Assert.Throws<InvalidOperationException>(() => ApplicationStore.Provision(directory.FullName));
        using (var restarted = Start())
            Assert.False(restarted.Check(person, Tenant, Org, client, false).Allowed);

        var file = Path.Combine(directory.FullName, "applications.db");
        File.Delete(file);
        using var lost = Start();
        Assert.Equal(503, Assert.Throws<StudioError>(() => lost.Check(person, Tenant, Org, client, false)).Status);
        Assert.False(File.Exists(file));
        File.WriteAllBytes(file, []);
        using var empty = Start();
        Assert.Equal(503, Assert.Throws<StudioError>(() => empty.Check(person, Tenant, Org, client, false)).Status);
        Assert.Throws<InvalidOperationException>(() => ApplicationStore.Provision(directory.FullName));
    }

    [Fact]
    public void SP09_hosted_startup_cannot_recreate_a_missing_policy_table()
    {
        using (var previous = Store())
            previous.Change(admin, Tenant, Org, true, new("policy", 0, AssignedOnly: true));
        using (var existing = Hosted(new FakeVault()))
            Assert.False(existing.Check(person, Tenant, Org, client, false).Allowed);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "applications.db"), Pooling = false
        }.ConnectionString))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DROP TABLE policy";
            cmd.ExecuteNonQuery();
        }
        using var broken = Hosted(new FakeVault());
        Assert.Equal(503, Assert.Throws<StudioError>(() => broken.Check(person, Tenant, Org, client, false)).Status);
    }

    [Theory]
    [InlineData("Production", "https://localhost:7243", false)]
    [InlineData("Staging", "https://127.0.0.1", false)]
    [InlineData("Development", "https://studio.example.org", false)]
    [InlineData("Development", "https://localhost:7243", true)]
    public async Task SP05_service_host_requires_development_and_loopback_for_local_storage(
        string environment, string origin, bool canSave)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IHostEnvironment>(new TestHost { EnvironmentName = environment });
        services.AddSingleton(protection);
        services.AddSingleton(Config(origin));
        services.AddSingleton<ApplicationStore>();
        services.AddHostedService(provider => provider.GetRequiredService<ApplicationStore>());
        await using var provider = services.BuildServiceProvider();
        var service = provider.GetRequiredService<IHostedService>();
        await service.StartAsync(default);
        var store = provider.GetRequiredService<ApplicationStore>();
        Assert.Same(service, store);
        Assert.Equal(canSave, store.StorageAvailable);
        await service.StopAsync(default);
        Assert.Empty(directory.EnumerateFileSystemInfos());
    }

    private sealed class TestHost : IHostEnvironment
    {
        public required string EnvironmentName { get; set; }
        public string ApplicationName { get; set; } = "Studio.Tests";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Theory]
    [InlineData("https://not-vault.example.org/")]
    [InlineData("https://vault.azure.net.example.org/")]
    [InlineData("https://example.vault.azure.net/private")]
    [InlineData("https://example.vault.azure.net:443/?secret=marker")]
    [InlineData("http://example.vault.azure.net/")]
    public void SP05_invalid_hosted_configuration_cannot_fall_back_to_local_storage(string vault)
    {
        using var store = new ApplicationStore(protection, Config(vault: vault));
        Assert.False(store.StorageAvailable);
    }

    [Fact]
    public async Task SP05_SP08_hosted_rotation_is_versioned_and_retirement_retries_after_restart()
    {
        ApplicationStore.Provision(directory.FullName);
        var vault = new FakeVault();
        using var store = Hosted(vault);
        var id = await store.SaveAsync(person, verified, client, "Private", Secret, false, 0, default);
        Assert.DoesNotContain(Secret.Secret!, Encoding.UTF8.GetString(Assert.Single(vault.Secrets).Value));
        var replacement = Secret with { Secret = "synthetic-rotated" };
        vault.Unavailable = true;
        var ex = await Assert.ThrowsAsync<StudioError>(() =>
            store.SaveAsync(person, verified, client, "Private", replacement, false, 0, default));
        Assert.Equal(503, ex.Status);
        Assert.DoesNotContain(Secret.Secret!, ex.ToString());
        vault.Unavailable = false;
        Assert.Equal(Secret.Secret, (await store.ResolveAsync(person, id, default)).Secret);
        Assert.Equal(id, await store.SaveAsync(person, verified, client, "Private", replacement, false, 0, default));
        Assert.Equal(2, vault.Secrets.Count);
        await using (await store.StageAsync(person, verified, client, "Discard", Secret, false, 0, default))
        {
            Assert.Equal(3, vault.Secrets.Count);
        }
        vault.Unavailable = true;
        await store.RetireAsync(default);
        Assert.Equal(3, vault.Secrets.Count);
        using var restarted = Hosted(vault);
        vault.Unavailable = false;
        await restarted.RetireAsync(default);
        Assert.Single(vault.Secrets);
        Assert.Equal(replacement.Secret, (await restarted.ResolveAsync(person, id, default)).Secret);
        using var local = Store();
        await Assert.ThrowsAsync<StudioError>(() => local.ResolveAsync(person, id, default));
        restarted.ForgetEnvironment(person, Tenant, Org);
        Assert.Empty(restarted.List(person));
        await restarted.RetireAsync(default);
        Assert.Empty(vault.Secrets);
    }

    [Fact]
    public async Task SP05_rollback_forgets_only_the_owner_and_queues_vault_retirement_without_network_access()
    {
        ApplicationStore.Provision(directory.FullName);
        var vault = new FakeVault();
        using (var active = Hosted(vault))
        {
            await active.SaveAsync(person, verified, client, "Private", Secret, false, 0, default);
            await active.SaveAsync(lead, verified, client, "Other", Secret, false, 0, default);
            await active.SaveAsync(admin, verified, client, "Shared", Secret, true, 0, default);
        }
        var cleanup = new DisabledApplicationCleanup(protection, Config("https://studio.example.org"));
        cleanup.Forget(person, new SavedCard(Guid.NewGuid(), verified.Environment, person, verified.UserId, Guid.NewGuid()));
        Assert.Equal(3, vault.Secrets.Count);
        using var enabled = Hosted(vault);
        Assert.Empty(enabled.Personal(person));
        Assert.Single(enabled.Personal(lead));
        Assert.Single(enabled.Describe(admin, Tenant, Org, true).Applications);
        await enabled.RetireAsync(default);
        Assert.Equal(2, vault.Secrets.Count);
    }

    [Fact]
    public async Task SP05_SP06_a_password_is_never_persisted_and_copied_blobs_fail_closed()
    {
        using var store = Store();
        byte[] bytes = [1, 3, 5, 7];
        var pfx = new ApplicationCredential("pfx", Pfx: bytes);
        await Assert.ThrowsAsync<StudioError>(() => store.SaveAsync(person, verified, client,
            "PFX", pfx with { Password = "marker" }, false, 0, default));
        var first = await store.SaveAsync(person, verified, client, "PFX", pfx, false, 0, default);
        var second = await store.SaveAsync(lead, verified, client, "PFX", pfx, false, 0, default);
        Assert.Equal(bytes, (await store.ResolveAsync(person, first, default)).Pfx);
        using (var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "applications.db"), Pooling = false
        }.ConnectionString))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE application SET material=(SELECT material FROM application WHERE id=$a) WHERE id=$b";
            cmd.Parameters.AddWithValue("$a", first.ToString("N"));
            cmd.Parameters.AddWithValue("$b", second.ToString("N"));
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }
        var ex = await Assert.ThrowsAsync<StudioError>(() => store.ResolveAsync(lead, second, default));
        Assert.Equal(503, ex.Status);
        Assert.Equal(bytes, (await store.ResolveAsync(person, first, default)).Pfx);
    }

    [Fact]
    public async Task SP08_stale_rotation_and_uncommitted_stage_cannot_publish_an_option()
    {
        using var store = Store();
        await using var stage = await store.StageAsync(person, verified, client, "Test", Secret, false, 0, default);
        Assert.Empty(store.List(person));
        var id = await store.SaveAsync(person, verified, client, "App", Secret, false, 0, default);
        Assert.Equal(409, Assert.Throws<StudioError>(() => store.Commit(stage)).Status);
        var first = Assert.Single(store.List(person));
        var replacement = Secret with { Secret = "replacement-example" };
        Assert.Equal(id, await store.SaveAsync(person, verified, client, "App", replacement, false, 0, default));
        Assert.False(store.IsCurrent(person, id, first.Revision));
        Assert.Equal(replacement.Secret, (await store.ResolveAsync(person, id, default)).Secret);
        await store.ForgetEnvironmentAsync(person, Tenant, Org, default);
        Assert.Empty(store.List(person));
    }

    [Fact]
    public async Task SP08_rotation_cannot_rebind_the_verified_identity_or_environment()
    {
        using var store = Store();
        var id = await store.SaveAsync(admin, verified, client, "Shared", Secret, true, 0, default);
        var previous = store.Describe(admin, Tenant, Org, true);
        foreach (var changed in new[]
        {
            verified with { UserId = Guid.NewGuid() },
            verified with { Environment = verified.Environment with { EnvironmentId = "replacement" } },
            verified with { Environment = verified.Environment with { ResourceOrigin = new("https://other.crm.dynamics.com") } }
        })
        {
            var ex = await Assert.ThrowsAsync<StudioError>(() =>
                store.SaveAsync(admin, changed, client, "Shared", Secret, true, previous.Revision, default));
            Assert.Equal(409, ex.Status);
        }
        var current = store.Describe(admin, Tenant, Org, true);
        Assert.Equal(previous.Revision, current.Revision);
        Assert.Equal(id, Assert.Single(current.Applications).Id);
    }

    [Fact]
    public async Task SP09_SP12_two_approvals_at_the_same_revision_publish_exactly_one_change()
    {
        using var left = Store();
        using var right = Store();
        await left.SaveAsync(admin, verified, client, "Shared", Secret, true, 0, default);
        var expected = right.Describe(admin, Tenant, Org, true).Revision;
        Task<int> Grant(ApplicationStore store, string level) => Task.Run(() =>
        {
            try
            {
                store.Change(admin, Tenant, Org, true, Command("grant", expected, person, level));
                return 200;
            }
            catch (StudioError error) { return error.Status; }
        });
        var results = await Task.WhenAll(Grant(left, "Metadata"), Grant(right, "Detail"));
        Assert.Equal([200, 409], results.Order().ToArray());
        var policy = left.Describe(admin, Tenant, Org, true);
        Assert.Equal(expected + 1, policy.Revision);
        Assert.Equal(results[0] == 200 ? "Metadata" : "Detail", Assert.Single(policy.Grants).Level);
    }

    [Fact]
    public async Task SP09_policy_changes_apply_to_each_user_and_invalidate_pending_reviews()
    {
        using var store = Store();
        var direct = await store.SaveAsync(person, verified, client, "Test", Secret, false, 0, default);
        await using var pending = await store.StageAsync(lead, verified, client, "Test", Secret, false, 0, default);
        Assert.True(store.Check(person, Tenant, Org, client, false).Allowed);
        store.Change(admin, Tenant, Org, true, new("policy", 0, AssignedOnly: true));
        Assert.False(store.Check(person, Tenant, Org, client, false).Allowed);
        Assert.Empty(store.List(person));
        Assert.Equal(direct, Assert.Single(store.Personal(person)).Id);
        Assert.Empty(store.Personal(lead));
        Assert.True(store.Check(person, Tenant, Guid.NewGuid(), client, false).Allowed);
        Assert.True(store.Check(person, Guid.NewGuid(), Org, client, false).Allowed);
        Assert.Throws<StudioError>(() => store.Commit(pending));
        await Assert.ThrowsAsync<StudioError>(() => store.ResolveAsync(person, direct, default));
        Assert.Equal(409, Assert.Throws<StudioError>(() =>
            store.Change(admin, Tenant, Org, true, new("policy", 0, AssignedOnly: false))).Status);
        await store.ForgetAsync(person, direct, default);
        Assert.Empty(store.Personal(person));
    }

    [Fact]
    public async Task SP10_manager_can_manage_others_within_scope_without_access_to_credentials_or_trace()
    {
        using var store = Store();
        var id = await store.SaveAsync(admin, verified, client, "Shared", Secret, true, 0, default);
        long Revision() => store.Describe(admin, Tenant, Org, true).Revision;
        void Manage(ApplicationChange action) => store.Change(lead, Tenant, Org, false, action);
        Denied(() => store.Describe(lead, Tenant, Org, false));
        store.Change(admin, Tenant, Org, true, Command("manager", Revision(), lead, "Classify"));
        Assert.Equal(verified.Environment, Assert.Single(store.Managed(lead)));
        Assert.Empty(store.List(lead));
        Assert.False(store.Check(lead, Tenant, Org, client, true).Allowed);
        await Assert.ThrowsAsync<StudioError>(() => store.ResolveAsync(lead, id, default));
        var manager = store.Describe(lead, Tenant, Org, false);
        Assert.False(manager.Administrator);
        Assert.Equal(client, Assert.Single(manager.Applications).ClientId);
        Denied(() => Manage(Command("grant", Revision(), lead, "Metadata")));
        Denied(() => Manage(Command("grant", Revision(), person, "Detail")));
        Denied(() => Manage(Command("grant", Revision(), person, "Classify", Guid.NewGuid())));
        Denied(() => Manage(Command("manager", Revision(), person, "Metadata")));
        Denied(() => Manage(new("disable", Revision(), client)));
        Denied(() => Manage(new("policy", Revision(), AssignedOnly: true)));
        Manage(Command("grant", Revision(), person, "Classify"));
        Assert.Equal("Classify", store.Check(person, Tenant, Org, client, true).Level);
        Manage(Command("revoke", Revision(), person));
        Denied(() => Manage(Command("grant", Revision(), person, "Classify")));
        store.Change(admin, Tenant, Org, true, Command("grant", Revision(), person, "Detail"));
        Denied(() => Manage(Command("grant", Revision(), person, "Metadata")));
        Denied(() => Manage(Command("revoke", Revision(), person)));
        store.Change(admin, Tenant, Org, true, Command("unmanage", Revision(), lead));
        Assert.Empty(store.Managed(lead));
        Denied(() => Manage(Command("grant", Revision(), person, "Metadata")));
    }

    [Fact]
    public async Task SP11_SP12_person_cap_survives_direct_entry_rotation_and_revocation()
    {
        using var store = Store();
        var sharedId = await store.SaveAsync(admin, verified, client, "Shared", Secret, true, 0, default);
        long Revision() => store.Describe(admin, Tenant, Org, true).Revision;
        Assert.False(store.Check(admin, Tenant, Org, client, true).Allowed);
        store.Change(admin, Tenant, Org, true, Command("grant", Revision(), person));
        Assert.Equal("Metadata", store.Check(person, Tenant, Org, client, true).Level);
        Assert.Equal("Metadata", store.Check(person, Tenant, Org, client, false).Level);
        Assert.False(store.Check(person with { TenantId = lead.TenantId }, Tenant, Org, client, true).Allowed);
        var previous = Assert.Single(store.List(person));
        Assert.Equal(sharedId, previous.Id);
        Assert.True(previous.Shared);
        await Assert.ThrowsAsync<StudioError>(() => store.ForgetAsync(person, sharedId, default));
        await store.ForgetEnvironmentAsync(person, Tenant, Org, default);
        Assert.Equal(Secret.Secret, (await store.ResolveAsync(person, sharedId, default)).Secret);
        var before = Revision();
        Assert.Equal(sharedId, await store.SaveAsync(admin, verified, client, "Shared",
            Secret with { Secret = "new-synthetic-value" }, true, before, default));
        Assert.True(Revision() > before);
        Assert.False(store.IsCurrent(person, sharedId, previous.Revision));
        Assert.Equal("new-synthetic-value", (await store.ResolveAsync(person, sharedId, default)).Secret);
        store.Change(admin, Tenant, Org, true, Command("revoke", Revision(), person));
        Assert.Empty(store.List(person));
        Assert.False(store.Check(person, Tenant, Org, client, false).Allowed);
        Assert.False(store.Check(person, Tenant, Org, client, true).Allowed);
        Assert.True(store.Check(person, Tenant, Org, Guid.NewGuid(), false).Allowed);
        await Assert.ThrowsAsync<StudioError>(() => store.ResolveAsync(person, sharedId, default));
        store.Change(admin, Tenant, Org, true, new("disable", Revision(), client));
        Assert.Empty(store.Describe(admin, Tenant, Org, true).Applications);
        Assert.False(store.Check(person, Tenant, Org, client, false).Allowed);
    }

    [Fact]
    public async Task SP12_withdrawal_during_vault_read_cannot_deliver_the_credential()
    {
        ApplicationStore.Provision(directory.FullName);
        var vault = new FakeVault();
        using var store = Hosted(vault);
        var sharedId = await store.SaveAsync(admin, verified, client, "Shared", Secret, true, 0, default);
        store.Change(admin, Tenant, Org, true, Command("grant", 1, person, "Detail"));
        vault.BeforeRelease = () => store.Change(admin, Tenant, Org, true, Command("revoke", 2, person));
        var ex = await Assert.ThrowsAsync<StudioError>(() => store.ResolveAsync(person, sharedId, default));
        Assert.Equal(409, ex.Status);
        Assert.False(store.Check(person, Tenant, Org, client, false).Allowed);
        Assert.Empty(store.List(person));
    }

    [Fact]
    public void SP12_decision_audit_rejects_user_content_and_records_only_opaque_identifiers()
    {
        using var store = Store();
        var error = Assert.Throws<StudioError>(() =>
            store.AuditDecision(person, verified.Environment, client, Secret.Secret!, 4, false));
        Assert.Equal(400, error.Status);
        store.AuditDecision(person, verified.Environment, client, "detail", 4, false);
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory.FullName, "applications.db"), Pooling = false
        }.ConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT actor,scope,client,action,revision FROM activity";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(person.Key, reader.GetString(0));
        Assert.Equal($"{Tenant:N}/{Org:N}", reader.GetString(1));
        Assert.Equal(client.ToString("N"), reader.GetString(2));
        Assert.Equal("detail.deny", reader.GetString(3));
        Assert.Equal(4, reader.GetInt64(4));
        Assert.False(reader.Read());
    }

    private sealed class FakeVault : IApplicationVault
    {
        public string Id => "synthetic";
        public Dictionary<string, byte[]> Secrets { get; } = new();
        public Action? BeforeRelease { get; set; }
        public bool Unavailable { get; set; }

        public Task<string> PutAsync(string name, byte[] data, CancellationToken ct)
        {
            if (Unavailable) throw new IOException(Secret.Secret);
            Secrets.Add(name, data.ToArray());
            return Task.FromResult("pinned-version");
        }

        public Task<byte[]> GetAsync(string name, string version, CancellationToken ct)
        {
            if (Unavailable || version != "pinned-version") throw new IOException(Secret.Secret);
            BeforeRelease?.Invoke();
            return Task.FromResult(Secrets[name].ToArray());
        }

        public Task DeleteAsync(string name, CancellationToken ct)
        {
            if (Unavailable) throw new IOException(Secret.Secret);
            Secrets.Remove(name);
            return Task.CompletedTask;
        }
    }
}
