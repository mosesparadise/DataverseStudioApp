namespace Studio.Correlation;

public static class CorrelationEngine
{
    /// <summary>
    /// Recompute from all loaded pages for one organization, principal and investigation.
    /// Null disables inference. Only qualified timing bounds should be supplied in production.
    /// </summary>
    public static Investigation Build(
        IReadOnlyList<TraceRow> rows, bool partial = false, TimeSpan? endpointError = null)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (endpointError < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(endpointError));

        var unique = new Dictionary<Guid, TraceRow>();
        var contested = new HashSet<Guid>();
        var invalid = 0;
        (Guid? Correlation, Guid? Singleton)? scope = null;
        foreach (var source in rows)
        {
            if (source.Id == Guid.Empty)
            {
                invalid++;
                continue;
            }

            var row = Normalize(source);
            (Guid?, Guid?) key = (row.CorrelationId, row.CorrelationId is null ? row.Id : null);
            scope ??= key;
            if (scope != key)
                throw new ArgumentException("Expected one correlation or one uncorrelated row.", nameof(rows));

            // Keep every delivery for this ID out of the graph until the adapter resolves it.
            if (!unique.TryAdd(row.Id, row) && unique[row.Id] != row)
                contested.Add(row.Id);
        }

        IReadOnlyList<TraceRow> ordered = [.. unique.Values
            .Where(r => !contested.Contains(r.Id))
            .OrderBy(r => r.StartedAt is null)
            .ThenBy(r => r.StartedAt)
            .ThenBy(r => r.StartedAt is not null && r.Depth is null)
            .ThenBy(r => r.StartedAt is not null ? r.Depth : null)
            .ThenByDescending(r => r.StartedAt is not null ? r.DurationMs : null)
            .ThenBy(r => r.StartedAt is null && r.CreatedAt is null)
            .ThenBy(r => r.StartedAt is null ? r.CreatedAt : null)
            .ThenBy(r => r.Id)];

        var operations = ordered.GroupBy(r => (r.RequestId, r.Message, r.Entity,
            Singleton: r.RequestId is null ? r.Id : Guid.Empty))
            .Select(g => new Operation(g.Key.RequestId, g.Key.Message, g.Key.Entity, [.. g.Select(r => r.Id)]));

        var conflicts = contested.Count > 0 || invalid > 0;
        partial |= conflicts;
        var links = new CallerIndex(ordered, endpointError, partial, conflicts);
        return new Investigation(ordered, [.. operations], [.. ordered.Select(links.Classify)],
            TraceStatistics.Measure(ordered), partial, [.. contested.Order()], invalid,
            "v1", endpointError?.TotalMilliseconds);
    }

    private static TraceRow Normalize(TraceRow row) => row with
    {
        CorrelationId = row.CorrelationId == Guid.Empty ? null : row.CorrelationId,
        RequestId = row.RequestId == Guid.Empty ? null : row.RequestId,
        StepId = row.StepId == Guid.Empty ? null : row.StepId,
        StartedAt = row.StartedAt?.ToUniversalTime(),
        CreatedAt = row.CreatedAt?.ToUniversalTime(),
        ConstructorStart = row.ConstructorStart?.ToUniversalTime(),
        Depth = row.Depth > 0 ? row.Depth : null,
        DurationMs = ValidDuration(row.StartedAt, row.DurationMs),
        ConstructorMs = ValidDuration(row.ConstructorStart, row.ConstructorMs)
    };

    private static int? ValidDuration(DateTimeOffset? start, int? ms)
    {
        if (ms is null or < 0) return null;
        if (start?.UtcTicks > DateTimeOffset.MaxValue.UtcTicks - ms.Value * TimeSpan.TicksPerMillisecond)
            return null;
        return ms;
    }

    internal static DateTimeOffset? End(this TraceRow row) =>
        row.DurationMs is int ms ? row.StartedAt?.AddTicks(ms * TimeSpan.TicksPerMillisecond) : null;
}
