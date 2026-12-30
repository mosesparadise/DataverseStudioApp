namespace Studio.Correlation;

internal static class TraceStatistics
{
    internal static TraceMetrics Measure(IReadOnlyList<TraceRow> ordered)
    {
        // Sweep the union in ticks. Nested calls contribute no extra covered time.
        DateTimeOffset? first = null;
        DateTimeOffset? last = null;
        long gapTicks = 0;
        foreach (var row in ordered)
        {
            if (row.Mode != 0 || row.DurationMs is not > 0 || row.StartedAt is not { } start)
                continue;
            var end = row.End()!.Value;
            first ??= start;
            if (start > last) gapTicks += (start - last.Value).Ticks;
            if (last is null || end > last) last = end;
        }

        var elapsed = last - first;
        var gaps = TimeSpan.FromTicks(gapTicks);
        var durations = ordered.Where(r => r.DurationMs.HasValue).ToArray();
        var classified = ordered.Count(r => r.HasException.HasValue);
        var requests = ordered.Where(r => r.RequestId.HasValue).Select(r => r.RequestId).Distinct().Count();
        return new TraceMetrics(
            ordered.Count, requests, ordered.Max(r => r.Depth),
            elapsed?.TotalMilliseconds, (elapsed - gaps)?.TotalMilliseconds,
            classified == 0 ? null : ordered.Count(r => r.HasException == true), classified,
            elapsed is null ? null : gaps.TotalMilliseconds, first,
            [.. Longest(durations)], [.. Reports(durations)], [.. Repetitions(ordered)]);
    }

    private static IEnumerable<ModeMaximum> Longest(IEnumerable<TraceRow> rows)
    {
        foreach (var mode in rows.GroupBy(r => r.Mode))
        {
            var maximum = mode.Max(r => r.DurationMs!.Value);
            yield return new ModeMaximum(mode.Key, maximum, [.. mode.Where(r => r.DurationMs == maximum).Select(r => r.Id)]);
        }
    }

    private static IEnumerable<DurationReport> Reports(IEnumerable<TraceRow> rows)
    {
        foreach (var group in rows.GroupBy(r => (r.TypeName, r.Message, r.Entity, r.Mode)))
        {
            var values = group.Select(r => r.DurationMs!.Value).Order().ToArray();
            var n = values.Length;
            var median = ((double)values[(n - 1) / 2] + values[n / 2]) / 2;
            // For integer n, ceil(0.95*n) equals n - floor(n/20).
            var rank = n - n / 20;
            var (type, message, entity, mode) = group.Key;
            yield return new DurationReport(type, message, entity, mode, n, median, n >= 20 ? values[rank - 1] : null);
        }
    }

    private static IEnumerable<Repetition> Repetitions(IEnumerable<TraceRow> rows)
    {
        var identified = rows.Where(r => r.CorrelationId.HasValue && r.Depth.HasValue &&
            !string.IsNullOrWhiteSpace(r.TypeName));
        foreach (var group in identified.GroupBy(r => (r.TypeName, r.StepId, r.Message, r.Entity)))
        {
            var previous = group.First();
            foreach (var current in group.Skip(1))
            {
                if (current.Depth > previous.Depth)
                {
                    yield return new Repetition(current.TypeName!, current.StepId, current.Message, current.Entity,
                        [.. group.Select(r => r.Id)]);
                    break;
                }
                previous = current;
            }
        }
    }
}
