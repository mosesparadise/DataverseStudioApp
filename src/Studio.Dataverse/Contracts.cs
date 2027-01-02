using Studio.Correlation;

namespace Studio.Dataverse;

/// <summary>Issued by tenant-filtered Global Discovery. Never bind this type from a client request.</summary>
public sealed record DataverseEnvironment(
    Guid TenantId, Guid OrganizationId, string? EnvironmentId, string Name, Uri ResourceOrigin, Uri ApiOrigin);

public sealed record VerifiedEnvironment(DataverseEnvironment Environment, Guid UserId, string Capture)
{
    public bool TraceAccess { get; init; } = true;
}

public sealed record TraceQuery(
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    Guid? RequestId = null,
    string? TypeName = null,
    string? Message = null,
    string? Entity = null,
    int? Mode = null,
    int? MinDepth = null,
    int? MaxDepth = null,
    int? MinDurationMs = null,
    Guid? StepId = null);

public sealed record TracePage(IReadOnlyList<TraceRow> Rows, bool Limited, IReadOnlyList<string> Warnings);

/// <summary>Ephemeral. The host must apply the customer's display policy before serializing any text.</summary>
public sealed record TraceDetail(string State, string? Text)
{
    public override string ToString() => State;
}

public sealed class DataverseException(string code, int statusCode, int? retryAfterSeconds = null) : Exception(code)
{
    public string Code { get; } = code;
    public int StatusCode { get; } = statusCode;
    public int? RetryAfterSeconds { get; } = retryAfterSeconds;
}
