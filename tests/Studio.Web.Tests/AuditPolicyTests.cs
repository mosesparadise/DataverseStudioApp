using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Studio.Dataverse;
using Xunit;

namespace Studio.Web.Tests;

public sealed class AuditPolicyTests : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("studio-audit-");
    private readonly IDataProtectionProvider protection = new EphemeralDataProtectionProvider();
    private readonly Clock clock = new();
    private readonly DataverseEnvironment target = new(Guid.NewGuid(), Guid.NewGuid(), "test", "Fixture",
        new("https://example.crm.dynamics.com"), new("https://example.api.crm.dynamics.com"));
    private readonly Guid admin = Guid.NewGuid(), manager = Guid.NewGuid(), guest = Guid.NewGuid();
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private AuditStore NewStore() => new(protection, new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?> { ["Studio:Audit:Directory"] = directory.FullName }).Build(), clock);
    private static void Reject(int status, Action action) =>
        Assert.Equal(status, Assert.Throws<StudioError>(action).Status);

    private AuditAdminState Change(AuditStore store, Guid actor, AuditCommand command) =>
        store.Administer(target, new(target.TenantId, actor, "test"), actor == admin, command);
    private AuditCommand Cmd(string action, int revision) => new(action, revision, Guid.NewGuid());
    private AuditAdminState Enrol(AuditStore store) => Change(store, admin, Cmd("enrol", 0));
    private AuditCommand Grant(int revision, Guid recipient, params string[] roles) =>
        Cmd("grant", revision) with { Member = new(recipient, roles) };

    [Fact]
    public void AT49_manager_tightening_is_immediate_relaxation_needs_exact_current_admin_approval()
    {
        using var store = NewStore();
        Reject(403, () => Change(store, manager, Cmd("enrol", 0)));
        var state = Enrol(store);
        var grant = Grant(state.Revision, manager, "manager");
        state = Change(store, admin, grant);
        Assert.Equal(state.Revision, Change(store, admin, grant).Revision);
        Reject(409, () => Change(store, admin, grant with { Action = "revoke" }));
        Reject(403, () => Change(store, manager, Grant(state.Revision, manager, "read")));
        var strict = state.Policy with { Fields = [new("account", "taxid", true)] };
        state = Change(store, manager, Cmd("policy", state.Revision) with { Policy = strict });
        Assert.True(Assert.Single(state.Policy.Fields).Mask);
        var relax = strict with { Fields = [new("account", "taxid", false)] };
        state = Change(store, manager, Cmd("policy", state.Revision) with { Policy = relax });
        var pending = Assert.IsType<AuditProposal>(state.Pending);
        Assert.True(Assert.Single(state.Policy.Fields).Mask);
        var approve = Cmd("approve", state.Revision) with { ProposalId = pending.Id };
        Reject(403, () => Change(store, manager, approve));
        Reject(409, () => Change(store, admin, approve with { ProposalId = Guid.NewGuid() }));
        state = Change(store, admin, approve);
        Assert.Null(state.Pending);
        Assert.False(Assert.Single(state.Policy.Fields).Mask);
        using var reopened = NewStore();
        Assert.Equal(state.Revision, Change(reopened, admin, Cmd("describe", 0)).Revision);
        Assert.DoesNotContain("taxid", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(directory.GetFiles("*.db").Single().FullName)));
    }

    [Fact]
    public void AT47_AT50_human_tenant_environment_app_revision_and_invitation_bind_the_read()
    {
        using var store = NewStore();
        var state = Enrol(store);
        var app = Guid.NewGuid();
        var grant = Grant(state.Revision, guest, "read") with { Member = new(guest, ["read"], app), Action = "invite" };
        state = Change(store, admin, grant);
        var invitation = Assert.Single(state.Invitations).Id;
        AuditAccess Check(Guid user, Guid? client, Guid? invite = null, int revision = 0) =>
            store.Authorize(target.TenantId, target.OrganizationId, user, client, revision, invite);
        Reject(403, () => Check(guest, app));
        Reject(403, () => Check(manager, app, invitation));
        var access = Check(guest, app, invitation);
        Assert.Equal(access.Revision, Check(guest, app, invitation).Revision);
        Reject(403, () => Check(guest, null));
        Reject(403, () => Check(guest, Guid.NewGuid()));
        Reject(403, () => store.Authorize(Guid.NewGuid(), target.OrganizationId, guest, app, 0));
        Reject(403, () => store.Authorize(target.TenantId, Guid.NewGuid(), guest, app, 0));
        var policy = state.Policy with { GraceMinutes = 6 };
        Reject(400, () => Change(store, admin, Cmd("policy", access.Revision) with { Policy = policy }));
        Change(store, admin, Cmd("policy", access.Revision) with { Policy = policy with { GraceMinutes = 5 } });
        Reject(409, () => Check(guest, app, revision: access.Revision));
        var live = Check(guest, app);
        Change(store, admin, grant with { Action = "revoke", Revision = live.Revision, OperationId = Guid.NewGuid() });
        Reject(403, () => Check(guest, app));
        Reject(403, () => Check(guest, app, invitation));
    }

    [Fact]
    public void AT57_cases_are_scoped_to_person_and_assignment_and_expire_from_capture()
    {
        using var store = NewStore();
        var app = Guid.NewGuid();
        var state = Enrol(store);
        state = Change(store, admin, Cmd("policy", state.Revision) with
        {
            Policy = state.Policy with { Sharing = true, Archive = true, EarlyDeletion = true }
        });
        foreach (var user in new[] { guest, manager, admin })
            state = Change(store, admin, Cmd("grant", state.Revision) with
            {
                Member = new(user, user == guest ? ["read", "share", "archive", "delete"] : ["read", "receive"], app)
            });
        AuditAccess Access(Guid human) => store.Authorize(target.TenantId, target.OrganizationId, human, app, state.Revision);
        var owner = Access(guest);
        var id = Guid.NewGuid();
        var request = new AuditCaseCommand("create", Guid.NewGuid(), AuditIds: [id], Snapshot: true,
            Archive: true, Annotation: "review");
        var evidence = new AuditSnapshot[] { new(id, ["taxid"]) };
        var item = Assert.Single(store.Cases(owner, request, evidence).Items);
        Assert.Equal(item.CaseId, Assert.Single(store.Cases(owner, request, evidence).Items).CaseId);
        Reject(409, () => store.Cases(owner, request with { Annotation = "verified" }, evidence));
        var open = new AuditCaseCommand("open", CaseId: item.CaseId);
        Reject(403, () => store.Cases(Access(manager), open));
        var invite = new AuditCaseCommand("share", Guid.NewGuid(), item.CaseId, item.Version, RecipientId: manager);
        item = Assert.Single(store.Cases(owner, invite).Items);
        Assert.Equal(item.Version, Assert.Single(store.Cases(owner, invite).Items).Version);
        Reject(409, () => store.Cases(owner, invite with { OperationId = Guid.NewGuid() }));
        var shared = Assert.Single(store.Cases(Access(manager), open).Items);
        Assert.False(shared.Archive);
        Assert.False(shared.Owner);
        Reject(403, () => store.Cases(Access(manager), request, evidence));
        var stop = new AuditCaseCommand("unshare", Guid.NewGuid(), item.CaseId, item.Version, RecipientId: manager);
        Reject(403, () => store.Cases(Access(manager), stop));
        item = Assert.Single(store.Cases(owner, stop).Items);
        Reject(403, () => store.Cases(Access(manager), open));
        item = Assert.Single(store.Cases(owner, invite with {OperationId = Guid.NewGuid(), Version = item.Version}).Items);
        Reject(403, () => store.Cases(Access(admin), open));
        clock.Now = clock.Now.AddDays(8);
        item = Assert.Single(store.Cases(owner, open).Items);
        Assert.Empty(item.Snapshots);
        Assert.False(item.Archive);
        Assert.Equal("review", item.Annotation);
        clock.Now = clock.Now.AddDays(23);
        item = Assert.Single(store.Cases(owner, open).Items);
        Assert.Null(item.Annotation);
        var delete = new AuditCaseCommand("delete", Guid.NewGuid(), item.CaseId, item.Version);
        Reject(403, () => store.Cases(Access(manager), delete));
        Assert.Empty(store.Cases(owner, delete).Items);
        Assert.Empty(store.Cases(owner, delete).Items);
        Reject(403, () => store.Cases(owner, open));
        Reject(403, () => store.Cases(owner, request, evidence));
    }

    [Fact]
    public void AT57_a_restored_older_database_cannot_revive_a_deleted_case_or_a_revoked_assignment()
    {
        using var store = NewStore();
        var state = Enrol(store);
        state = Change(store, admin, Cmd("policy", state.Revision) with
        {
            Policy = state.Policy with { Sharing = true, EarlyDeletion = true }
        });
        state = Change(store, admin, Grant(state.Revision, guest, "read", "share", "delete"));
        var access = store.Authorize(target.TenantId, target.OrganizationId, guest, null, state.Revision);
        var id = Guid.NewGuid();
        var item = Assert.Single(store.Cases(access, new("create", Guid.NewGuid(), AuditIds: [id]),
            [new(id, [])]).Items);
        var path = Path.Combine(directory.FullName, "audit.db");
        var backup = File.ReadAllBytes(path);
        store.Cases(access, new("delete", Guid.NewGuid(), item.CaseId, item.Version));
        Change(store, admin, Grant(state.Revision, guest, "read", "share", "delete") with {Action = "revoke"});
        File.WriteAllBytes(path, backup);
        using var restored = NewStore();
        Reject(503, () => restored.Cases(access, new("open", CaseId: item.CaseId)));
        Reject(503, () => restored.Authorize(target.TenantId, target.OrganizationId, guest, null, 0));
    }

    [Fact]
    public void AT50_service_filters_current_and_historical_values_labels_links_and_unknown_fields()
    {
        var policy = AuditPolicy.Default with { Fields = [new("account", "count", true), new("account", "owner", true)] };
        var table = new AuditTable("account", "accounts", "accountid", "name", true,
            [new("count", "Integer", false, true, true), new("status", "Integer", false, true, true),
                new("protected", "Integer", true, true, true)]);
        var amount = new AuditValue("number", "45", "label-marker");
        var detail = new AuditDetail("AttributeAuditDetail", [new("count", amount, null),
            new("status", amount, amount), new("protected", amount, null), new("unknown", amount, null)])
            { Links = [new("owner", "contact", Guid.NewGuid())] };
        var safe = ManagedAudit.Project(policy, "account", table, detail);
        Assert.Empty(safe.Links);
        Assert.Equal("45", safe.Changes.Single(c => c.Field == "status").OldValue?.Value);
        Assert.All(safe.Changes, c => Assert.Null(c.OldValue?.Label));
        Assert.All(safe.Changes.Where(c => c.Field != "status"), c => Assert.Equal("masked", c.OldValue?.Kind));
        Assert.All(ManagedAudit.Project(policy, "other", table, detail).Changes, c => Assert.Null(c.OldValue?.Value));
        Assert.Equal("masked", ManagedAudit.ProjectValue(policy, table, "count", amount)?.Kind);
    }

    public void Dispose() => directory.Delete(true);
}
