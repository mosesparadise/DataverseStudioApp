namespace Studio.Correlation;

/// <summary>A single authorized correlation, or one execution without a correlation ID.</summary>
public sealed record Investigation(
    IReadOnlyList<TraceRow> Rows,
    IReadOnlyList<Operation> Operations,
    IReadOnlyList<CallerEvidence> Links,
    TraceMetrics Metrics,
    bool Partial,
    IReadOnlyList<Guid> ContestedIds,
    int InvalidRowCount,
    string PolicyVersion,
    double? EndpointErrorMs);

/// <summary>Observed grouping only. A missing request ID always gets its own group.</summary>
public sealed record Operation(Guid? RequestId, string? Message, string? Entity, IReadOnlyList<Guid> RowIds);

/// <summary>Endpoints are recorded once per execution. Candidate IDs refer to other entries in Links.</summary>
public sealed record CallerEvidence(
    Guid RowId,
    string Status,
    Guid? ParentId,
    string Reason,
    IReadOnlyList<Guid> StrictCandidates,
    IReadOnlyList<Guid> UncertainCandidates,
    bool Provisional,
    DateTimeOffset? Start,
    DateTimeOffset? End);

public sealed record TraceMetrics(
    int ExecutionCount,
    int RequestCount,
    int? MaxDepth,
    double? SyncWindowMs,
    double? SyncCoveredMs,
    int? ExceptionCount,
    int ClassifiedCount,
    double? SyncGapMs,
    DateTimeOffset? SyncStart,
    IReadOnlyList<ModeMaximum> Longest,
    IReadOnlyList<DurationReport> Durations,
    IReadOnlyList<Repetition> Repetitions);

public sealed record ModeMaximum(int? Mode, int DurationMs, IReadOnlyList<Guid> RowIds);

public sealed record DurationReport(
    string? TypeName, string? Message, string? Entity, int? Mode, int Count, double MedianMs, int? P95Ms);

public sealed record Repetition(
    string TypeName, Guid? StepId, string? Message, string? Entity, IReadOnlyList<Guid> RowIds);
