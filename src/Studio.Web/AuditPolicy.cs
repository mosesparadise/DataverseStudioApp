using System.Text.RegularExpressions;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed record AuditRule(string Table, string Field, bool Mask);
internal sealed record AuditPolicy(bool ServiceOnly, int GraceMinutes, AuditRule[] Fields, string MicrosoftReveal,
    string ApplicationReveal, int MaxDays, int PageSize, int SnapshotDays, int NoteDays, bool Archive,
    string TraceLookup, int MaxPages, bool Sharing, bool EarlyDeletion)
{
    public static AuditPolicy Default { get; } = new(true, 0, [], "masked", "masked", 7, 100, 7, 30, false,
        "off", 10, false, false);

    private static int Reveal(string level) => level switch
    {
        "masked" => 0, "field" => 1, "session" => 2, _ => throw StudioError.Invalid()
    };

    private static int Lookup(string mode) => mode switch
    {
        "off" => 0, "manual" => 1, "auto" => 2, _ => throw StudioError.Invalid()
    };

    public void Validate()
    {
        static bool Valid(string? id) => id is { Length: > 0 and <= 128 } &&
            Regex.IsMatch(id, @"\A[a-z][a-z0-9_]*\z", RegexOptions.NonBacktracking);
        if (GraceMinutes is < 0 or > 5 || MaxDays is < 1 or > 31 || PageSize is < 1 or > 250 ||
            MaxPages is < 1 or > 40 || SnapshotDays is < 1 or > 365 || NoteDays is < 1 or > 365 ||
            Archive && !Sharing || Fields is not { Length: <= 128 } ||
            Fields.Any(r => r == null || !Valid(r.Table) || !Valid(r.Field)) ||
            Fields.DistinctBy(r => (r.Table, r.Field)).Count() != Fields.Length)
            throw StudioError.Invalid();
        Reveal(MicrosoftReveal);
        Reveal(ApplicationReveal);
        Lookup(TraceLookup);
    }

    // Conservative diff. Removing an explicit mask is a relaxation even when auto-detection would mask it.
    public bool Tightens(AuditPolicy previous) =>
        (ServiceOnly || !previous.ServiceOnly) && GraceMinutes <= previous.GraceMinutes &&
        Reveal(MicrosoftReveal) <= Reveal(previous.MicrosoftReveal) &&
        Reveal(ApplicationReveal) <= Reveal(previous.ApplicationReveal) &&
        MaxDays <= previous.MaxDays && PageSize <= previous.PageSize && MaxPages <= previous.MaxPages &&
        SnapshotDays <= previous.SnapshotDays && NoteDays <= previous.NoteDays &&
        (!Archive || previous.Archive) && (!Sharing || previous.Sharing) &&
        (!EarlyDeletion || previous.EarlyDeletion) && Lookup(TraceLookup) <= Lookup(previous.TraceLookup) &&
        previous.Fields.Where(r => r.Mask).All(Fields.Contains) &&
        Fields.Where(r => !r.Mask).All(previous.Fields.Contains);
}

internal sealed record AuditMember(Guid ObjectId, string[] Roles, Guid? ClientId = null)
{
    public bool Has(string role) => Roles.Contains(role);
    public void Validate()
    {
        if (ObjectId == Guid.Empty || ClientId == Guid.Empty || Roles is not { Length: > 0 and <= 6 } ||
            Roles.Any(r => r is not ("manager" or "read" or "receive" or "share" or "archive" or "delete")) ||
            ClientId != null && Has("manager") || Roles.Distinct().Count() != Roles.Length ||
            !Has("read") && (Has("receive") || Has("share") || Has("archive") || Has("delete")))
            throw StudioError.Invalid();
    }
}
internal sealed record AuditInvitation(Guid Id, AuditMember Member, DateTimeOffset Expires, bool Accepted = false);
internal sealed record AuditProposal(Guid Id, Guid Author, int Revision, AuditPolicy Policy);
internal sealed record AuditDecision(Guid Actor, DateTimeOffset Time, string Action, int Revision, string Reason);
internal sealed record AuditCommand(string Action, int Revision, Guid OperationId, AuditPolicy? Policy = null,
    AuditMember? Member = null, Guid? ProposalId = null, string Reason = "policy-review");
internal sealed record AuditAdminState(bool Administrator, int Revision, AuditPolicy Policy, AuditProposal? Pending,
    AuditMember[] Members, AuditInvitation[] Invitations, AuditDecision[] History);
internal sealed record AuditAccess(DataverseEnvironment Target, int Revision, AuditPolicy Policy, AuditMember Member)
{
    public bool CanShare => Policy.Sharing && Member.Has("share");
    public bool Sharing => CanShare || Policy.Sharing && Member.Has("receive");
    public bool Archives => Policy.Archive && Member.Has("archive");
    public bool CanDelete => Policy.EarlyDeletion && Member.Has("delete");
    public object View(Guid userId) => new
    {
        UserId = userId, Target.OrganizationId,
        Revision, ServiceOnly = Policy.ServiceOnly || Member.ClientId != null, Policy.GraceMinutes,
        Policy.Fields, Policy.MicrosoftReveal, Policy.ApplicationReveal, Policy.MaxDays, Policy.PageSize,
        Policy.SnapshotDays, Policy.NoteDays, Policy.Archive, Policy.TraceLookup, Policy.MaxPages,
        Sharing, CanShare, Archives, CanDelete
    };
}
