namespace Studio.Correlation;

/// <summary>Authorized execution metadata. Null classification means the exception was not checked.</summary>
public sealed record TraceRow(
    Guid Id,
    Guid? CorrelationId,
    Guid? RequestId,
    string? TypeName,
    string? Message,
    string? Entity,
    int? Depth,
    int? Mode,
    int? OperationType,
    Guid? StepId,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? StartedAt,
    int? DurationMs,
    DateTimeOffset? ConstructorStart = null,
    int? ConstructorMs = null,
    bool? HasException = null);
