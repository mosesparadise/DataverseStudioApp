using System.Text.Json.Serialization;

namespace Studio.Dataverse;

// These are unmasked transport models. Keep them in the trusted worker and project
// through the active privacy policy before rendering, exporting or persisting anything.
public sealed record AuditQuery(DateTimeOffset From, DateTimeOffset To, string? Table = null,
    Guid? RecordId = null, Guid? ActorId = null, int? Operation = null, Guid? TransactionId = null, int PageSize = 100)
{
    public override string ToString() => nameof(AuditQuery);
}

public sealed record AuditEvent(Guid AuditId, DateTimeOffset CreatedOn, string? Table, Guid? RecordId,
    Guid? ActorId, Guid? CallingUserId, int Operation, int Action, Guid? TransactionId)
{
    // Dataverse uses operation 2 for both record updates and audit configuration.
    // A missing record ID alone does not establish that this is a settings change.
    [JsonIgnore]
    public bool IsTableAuditChange => Action == 102;

    [JsonIgnore]
    public string OperationLabel => IsTableAuditChange ? "Table auditing changed" : Operation switch
    {
        1 => "Create", 2 => "Update", 3 => "Delete", 4 => "Access", _ => "Other"
    };

    public override string ToString() => nameof(AuditEvent);
}

public sealed record AuditPage(IReadOnlyList<AuditEvent> Rows, AuditCursor? Next);

/// <summary>Opaque continuation. Valid only for the same identity, environment and query.</summary>
public sealed class AuditCursor
{
    internal VerifiedEnvironment Scope { get; }
    internal AuditQuery Query { get; }
    internal Uri Next { get; }
    internal HashSet<string> Seen { get; }

    internal AuditCursor(VerifiedEnvironment scope, AuditQuery query, Uri next, HashSet<string> seen)
    {
        Scope = scope;
        Query = query;
        Next = next;
        Seen = seen;
    }
}

public sealed record AuditDetail(string Kind, IReadOnlyList<AuditChange> Changes)
{
    public bool Partial { get; init; }
    public IReadOnlyList<AuditLink> Links { get; init; } = [];
}

public sealed record AuditLink(string Relationship, string Table, Guid RecordId)
{
    public override string ToString() => nameof(AuditLink);
}
public sealed record AuditChange(string Field, AuditValue? OldValue, AuditValue? NewValue);

/// <summary>A missing side of a change is absent. Only an explicit JSON null has Kind "null".</summary>
public sealed record AuditValue(string Kind, string? Value, string? Label = null,
    string? LookupTable = null, bool Truncated = false)
{
    public override string ToString() => nameof(AuditValue);
}

public sealed record AuditTable(string Table, string EntitySet, string PrimaryId,
    string? PrimaryName, bool? AuditingEnabled, IReadOnlyList<AuditField> Fields);

public sealed record AuditField(string Field, string Type, bool Secured, bool? AuditingEnabled, bool Readable);

public sealed record AuditRecord(Guid RecordId, string? Name)
{
    public override string ToString() => nameof(AuditRecord);
}
