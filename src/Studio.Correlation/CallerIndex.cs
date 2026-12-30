namespace Studio.Correlation;

/// <summary>Policy v1. Build once per snapshot and visit children in ascending UTC start order.</summary>
internal sealed class CallerIndex(
    IReadOnlyList<TraceRow> rows, TimeSpan? endpointError, bool partial, bool conflicts)
{
    private const int PerExecutionLimit = 100;
    private int _remaining = 20_000;

    // The two compared endpoints each have this error. Widen the math before doubling
    // so even maximal TimeSpan values and timestamps near UTC extremes are safe.
    private readonly Int128 _margin = 2 * (Int128)endpointError.GetValueOrDefault().Ticks;
    private readonly Dictionary<int, DepthBucket> _depths = endpointError is null || conflicts
        ? []
        : rows.Where(r => r.Mode == 0 && r.Depth.HasValue && r.DurationMs != 0)
            .GroupBy(r => r.Depth!.Value)
            .ToDictionary(g => g.Key, g => new DepthBucket(g));

    internal CallerEvidence Classify(TraceRow row)
    {
        var end = row.End();
        CallerEvidence Result(string status, string reason, Guid? parent = null,
            IReadOnlyList<Guid>? strictIds = null, IReadOnlyList<Guid>? uncertainIds = null) =>
            new(row.Id, status, parent, reason, strictIds ?? [], uncertainIds ?? [], partial, row.StartedAt, end);

        if (row.Mode != 0) return Result("independent", row.Mode == 1 ? "async" : "unknownMode");
        if (row.CorrelationId is null) return Result("standalone", "missingCorrelation");
        if (row.Depth is null) return Result("unresolved", "unknownDepth");
        if (row.Depth == 1) return Result("topLevelObserved", "depthOne");
        if (row.StartedAt is null || end is null || row.DurationMs == 0)
            return Result("unresolved", "unplaced");
        if (endpointError is null) return Result("unavailable", "precisionUnverified");
        if (conflicts) return Result("unresolved", "conflictingDelivery");
        if (!_depths.TryGetValue(row.Depth.Value - 1, out var bucket))
            return Result("unresolved", "noEnclosingCaller");

        var strict = new List<Guid>();
        var uncertain = new List<Guid>();
        var startTicks = row.StartedAt.Value.UtcTicks;
        var endTicks = end.Value.UtcTicks;
        foreach (var parent in bucket.Possible(startTicks + _margin, endTicks - _margin))
        {
            if (_remaining == 0 || strict.Count + uncertain.Count == PerExecutionLimit)
                return Result("unresolved", "candidateLimit", null, [.. strict], [.. uncertain]);

            _remaining--;
            if (parent.StartedAt is { } start && parent.End() is { } finish &&
                startTicks - start.UtcTicks > _margin && finish.UtcTicks - endTicks > _margin)
                strict.Add(parent.Id);
            else
                uncertain.Add(parent.Id);
        }

        if (strict.Count >= 2)
            return Result("ambiguous", "multipleEnclosures", null, [.. strict], [.. uncertain]);
        if (uncertain.Count > 0)
            return Result("unresolved", "uncertainTiming", null, [.. strict], [.. uncertain]);
        if (strict.Count == 1)
            return Result("inferred", "uniqueStrictEnclosure", strict[0], [strict[0]]);
        return Result("unresolved", "noEnclosingCaller");
    }

    // Parent start eligibility is monotonic as child starts increase. Insert each
    // timed row once. Sorting by end descending lets us stop at the first excluded
    // interval even when the next child's duration is much shorter.
    private sealed class DepthBucket(IEnumerable<TraceRow> rows)
    {
        private readonly TraceRow[] _timed = [.. rows.Where(r => r.End().HasValue)];
        private readonly TraceRow[] _untimed = [.. rows.Where(r => !r.End().HasValue).OrderBy(r => r.StartedAt)];
        private readonly SortedSet<TraceRow> _eligible = new(Comparer<TraceRow>.Create((x, y) =>
        {
            var byEnd = Nullable.Compare(y.End(), x.End());
            return byEnd != 0 ? byEnd : x.Id.CompareTo(y.Id);
        }));
        private int _next;

        internal IEnumerable<TraceRow> Possible(Int128 latestStart, Int128 earliestEnd)
        {
            // Null starts sort first. Even with no duration, a known start can rule a row out.
            foreach (var missing in _untimed)
            {
                if (missing.StartedAt is { } start && start.UtcTicks > latestStart) break;
                yield return missing;
            }

            while (_next < _timed.Length && _timed[_next].StartedAt!.Value.UtcTicks <= latestStart)
                _eligible.Add(_timed[_next++]);
            foreach (var parent in _eligible)
            {
                if (parent.End()!.Value.UtcTicks < earliestEnd) yield break;
                yield return parent;
            }
        }
    }
}
