using System.Text.Json;
using Xunit;

namespace Studio.Correlation.Tests;

public sealed class CorrelationTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-02-03T12:45:30.1234567Z");
    private static readonly Guid CorrelationId = Guid.Parse("e9f881a8-f419-4a34-84ec-4b88669d2ae2");
    private static readonly Guid StepId = Guid.Parse("7d2a25f3-73d9-47fe-bef1-94b4e1a67f55");

    private static TraceRow Row(int number, int? depth, int? offset, int? duration, int? mode = 0) =>
        new(new Guid(number, 0, 0, new byte[8]), CorrelationId, null, "Example.Validate", "Create", "account",
            depth, mode, 1, StepId, Start, offset.HasValue ? Start.AddMilliseconds(offset.Value) : null, duration);

    private static Dictionary<string, TraceRow> Fixture(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "trace-cases.json")));
        var sample = doc.RootElement.GetProperty("cases").EnumerateArray()
            .Single(c => c.GetProperty("id").GetString() == name);
        return sample.GetProperty("rows").EnumerateArray().ToDictionary(
            row => row.GetProperty("alias").GetString()!,
            row => new TraceRow(
                row.GetProperty("plugintracelogid").GetGuid(),
                row.GetProperty("correlationid").Deserialize<Guid?>(),
                row.GetProperty("requestid").Deserialize<Guid?>(),
                row.GetProperty("typename").GetString(),
                row.GetProperty("messagename").GetString(),
                row.GetProperty("primaryentity").GetString(),
                row.GetProperty("depth").Deserialize<int?>(),
                row.GetProperty("mode").Deserialize<int?>(),
                row.GetProperty("operationtype").Deserialize<int?>(),
                row.GetProperty("pluginstepid").Deserialize<Guid?>(),
                row.GetProperty("createdon").Deserialize<DateTimeOffset?>(),
                row.GetProperty("performanceexecutionstarttime").Deserialize<DateTimeOffset?>(),
                row.GetProperty("performanceexecutionduration").Deserialize<int?>(),
                HasException: !string.IsNullOrWhiteSpace(row.GetProperty("exceptiondetails").GetString())));
    }

    private static CallerEvidence Link(Investigation result, TraceRow row) =>
        result.Links.Single(link => link.RowId == row.Id);

    [Fact]
    public void F01_F02_Pricing_keeps_requests_distinct_from_caller_evidence()
    {
        var f = Fixture("fault");
        var actual = CorrelationEngine.Build([.. f.Values.Reverse()], endpointError: TimeSpan.Zero);
        Assert.Equal(new[] { f["V"], f["A"], f["B"], f["C"] }, actual.Rows);
        Assert.Equal(4, actual.Metrics.ExecutionCount);
        Assert.Equal(3, actual.Metrics.RequestCount);
        Assert.Equal(3, actual.Metrics.MaxDepth);
        Assert.Equal(3, actual.Metrics.ExceptionCount);
        Assert.Equal(4, actual.Metrics.ClassifiedCount);
        Assert.Equal(270d, actual.Metrics.SyncWindowMs);
        Assert.Equal(262d, actual.Metrics.SyncCoveredMs);
        Assert.Equal(8d, actual.Metrics.SyncGapMs);
        Assert.Equal(new[] { f["V"].Id, f["A"].Id }, actual.Operations[0].RowIds);
        Assert.Null(Link(actual, f["A"]).ParentId);
        Assert.Equal(f["A"].Id, Link(actual, f["B"]).ParentId);
        Assert.Equal(f["B"].Id, Link(actual, f["C"]).ParentId);
        Assert.Equal("inferred", Link(actual, f["C"]).Status);
        Assert.False(Link(actual, f["C"]).Provisional);
    }

    [Fact]
    public void F03_Later_page_withdraws_provisional_parent_and_page_order_does_not_matter()
    {
        var f = Fixture("overlap");
        var first = f.Where(x => x.Key != "X").Select(x => x.Value).ToList();
        var initial = CorrelationEngine.Build(first, partial: true, endpointError: TimeSpan.Zero);
        Assert.True(Link(initial, f["C"]).Provisional);
        Assert.Equal(f["B"].Id, Link(initial, f["C"]).ParentId);
        var complete = CorrelationEngine.Build([.. first, f["X"], f["X"]], endpointError: TimeSpan.Zero);
        var reverse = CorrelationEngine.Build([f["X"], .. first.AsEnumerable().Reverse()], endpointError: TimeSpan.Zero);
        var link = Link(complete, f["C"]);
        Assert.Equal("ambiguous", link.Status);
        Assert.Null(link.ParentId);
        Assert.Equal(new[] { f["B"].Id, f["X"].Id }, link.StrictCandidates.OrderBy(x => x));
        Assert.Equal(JsonSerializer.Serialize(complete), JsonSerializer.Serialize(reverse));
    }

    [Fact]
    public void F04_Async_job_has_no_inferred_parent_or_effect_on_sync_window()
    {
        var f = Fixture("async");
        var actual = CorrelationEngine.Build([.. f.Values], endpointError: TimeSpan.Zero);
        Assert.Equal(250d, actual.Metrics.SyncWindowMs);
        Assert.Equal(240d, actual.Metrics.SyncCoveredMs);
        Assert.Equal(10d, actual.Metrics.SyncGapMs);
        Assert.Equal("independent", Link(actual, f["E"]).Status);
        Assert.Null(Link(actual, f["E"]).ParentId);
        Assert.Equal(30_000d, (f["E"].StartedAt!.Value - actual.Metrics.SyncStart!.Value).TotalMilliseconds);
        Assert.Equal(80, actual.Metrics.Longest.Single(l => l.Mode == 1).DurationMs);
    }

    [Fact]
    public void F05_Unplaced_duration_and_missing_classifications_stay_distinct_from_zero()
    {
        var f = Fixture("sparse");
        var actual = CorrelationEngine.Build([f["C"]], endpointError: TimeSpan.Zero);
        var row = Assert.Single(actual.Rows);
        Assert.Equal(60, row.DurationMs);
        Assert.Equal(3, row.Depth);
        Assert.Null(row.StartedAt);
        Assert.Null(actual.Metrics.SyncWindowMs);
        Assert.Null(actual.Metrics.SyncCoveredMs);
        Assert.Equal("unplaced", Link(actual, row).Reason);
        var hidden = CorrelationEngine.Build([row with { HasException = null }]);
        Assert.Null(hidden.Metrics.ExceptionCount);
        Assert.Equal(0, hidden.Metrics.ClassifiedCount);
    }

    [Fact]
    public void F05_Live_default_and_imprecise_clocks_do_not_imply_a_caller()
    {
        var f = Fixture("fault");
        var actual = CorrelationEngine.Build([.. f.Values]);
        Assert.Equal(3, actual.Metrics.RequestCount);
        Assert.Equal("precisionUnverified", Link(actual, f["C"]).Reason);
        Assert.All(actual.Links, link => Assert.Null(link.ParentId));
        var uncertain = CorrelationEngine.Build([.. f.Values], endpointError: TimeSpan.FromMilliseconds(22.5));
        Assert.Equal("uncertainTiming", Link(uncertain, f["C"]).Reason);
        Assert.Contains(f["B"].Id, Link(uncertain, f["C"]).UncertainCandidates);
        Assert.Throws<ArgumentOutOfRangeException>(() => CorrelationEngine.Build([.. f.Values], endpointError: TimeSpan.FromTicks(-1)));
    }

    [Fact]
    public void F06_Mixed_correlations_and_unrelated_singletons_never_merge()
    {
        var a = Row(1, 1, 1, 100);
        var b = Row(2, 2, 2, 12);
        Assert.Throws<ArgumentException>(() => CorrelationEngine.Build([a, b with { CorrelationId = Guid.NewGuid() }]));
        Assert.Throws<ArgumentException>(() => CorrelationEngine.Build(
            [a with { CorrelationId = Guid.Empty }, b with { CorrelationId = null }]));
        var singleton = CorrelationEngine.Build([a with { CorrelationId = Guid.Empty }]);
        Assert.Equal("standalone", Assert.Single(singleton.Links).Status);
        var merged = CorrelationEngine.Build([a, b, b]);
        Assert.Equal(2, merged.Operations.Count);
        Assert.Equal(0, merged.Metrics.RequestCount);
        Assert.Equal(2, merged.Metrics.ExecutionCount);
    }

    [Fact]
    public void F06_Conflicts_and_missing_primary_keys_quarantined_without_false_inference()
    {
        var a = Row(1, 1, 0, 100);
        var b = Row(2, 2, 30, 10);
        var c = Row(3, 1, 1, 95);
        var result = CorrelationEngine.Build([a, b, c, c with { DurationMs = 90 }, c, Row(0, 1, 5, 60)], endpointError: TimeSpan.Zero);
        Assert.True(result.Partial);
        Assert.Equal(2, result.Rows.Count);
        Assert.Contains(c.Id, result.ContestedIds);
        Assert.Equal(1, result.InvalidRowCount);
        Assert.Null(Link(result, b).ParentId);
    }

    [Fact]
    public void F06_Stable_sort_markers_overflow_and_unknown_values()
    {
        var unplaced = Row(7, 4, null, 5);
        var timed = Row(8, 3, 0, 5);
        var point = Row(3, 1, 0, 0);
        var invalid = Row(5, 0, 0, -1) with { ConstructorMs = -4 };
        var overflow = Row(4, 1, 1, 5) with { StartedAt = DateTimeOffset.MaxValue };
        var unknownMode = Row(1, 1, 0, 100, 7);
        var tie = Row(6, 3, 0, 5);
        var result = CorrelationEngine.Build([unplaced, timed, point, invalid, overflow, unknownMode, tie], endpointError: TimeSpan.Zero);
        Assert.Equal(new[] { unknownMode.Id, point.Id, tie.Id, timed.Id, invalid.Id, overflow.Id, unplaced.Id },
            result.Rows.Select(x => x.Id));
        Assert.Equal(5d, result.Metrics.SyncWindowMs);
        Assert.Equal(5d, result.Metrics.SyncCoveredMs);
        Assert.Null(result.Rows[4].Depth);
        Assert.Null(result.Rows[4].DurationMs);
        Assert.Null(result.Rows[4].ConstructorMs);
        Assert.Null(result.Rows[5].DurationMs);
        Assert.Equal("independent", Link(result, unknownMode).Status);
        Assert.Equal("noEnclosingCaller", Link(result, tie).Reason);
    }

    [Fact]
    public void F03_Missing_or_tied_candidate_blocks_an_otherwise_unique_match()
    {
        var a = Row(1, 1, 0, 200);
        var b = Row(2, 2, 20, 40);
        foreach (var other in new[] { Row(3, 1, null, 90), Row(3, 1, 20, 100), Row(3, 1, 1, 59) })
        {
            var link = Link(CorrelationEngine.Build([a, b, other], endpointError: TimeSpan.Zero), b);
            Assert.Null(link.ParentId);
            Assert.Equal("uncertainTiming", link.Reason);
            Assert.Equal(a.Id, Assert.Single(link.StrictCandidates));
            Assert.Equal(other.Id, Assert.Single(link.UncertainCandidates));
        }
    }

    [Fact]
    public void F03_Exhausted_candidate_budget_never_yields_a_parent()
    {
        var parents = Enumerable.Range(1, 101).Select(n => Row(n, 1, 0, 300));
        var child = Row(111, 2, 50, 50);
        var graph = CorrelationEngine.Build([.. parents, child], endpointError: TimeSpan.Zero);
        var link = Link(graph, child);
        Assert.Null(link.ParentId);
        Assert.Equal("candidateLimit", link.Reason);
        Assert.True(link.StrictCandidates.Count <= 100);
    }

    [Fact]
    public void F07_Equivalent_scopes_use_independent_snapshots()
    {
        var visible = Row(1, 1, 10, 150) with { HasException = true };
        var first = CorrelationEngine.Build([visible]);
        var second = CorrelationEngine.Build([visible with { HasException = null }]);
        Assert.Equal(1, first.Metrics.ExceptionCount);
        Assert.Null(second.Metrics.ExceptionCount);
        Assert.Null(Assert.Single(second.Rows).HasException);
    }

    [Fact]
    public void F11_Duration_reports_keep_median_p95_threshold_and_tied_maxima()
    {
        var rows = Enumerable.Range(1, 20).Select(n => Row(n, n, 0, n)).ToArray();
        var belowThreshold = CorrelationEngine.Build(rows[..19]);
        Assert.Null(Assert.Single(belowThreshold.Metrics.Durations).P95Ms);
        var current = CorrelationEngine.Build(rows);
        var report = Assert.Single(current.Metrics.Durations);
        Assert.Equal(19, report.P95Ms);
        Assert.Equal(10.5, report.MedianMs);
        Assert.Equal(20, Assert.Single(current.Metrics.Repetitions).RowIds.Count);
        var ties = CorrelationEngine.Build([.. rows, Row(21, 1, null, 20)]);
        Assert.Equal(2, Assert.Single(ties.Metrics.Longest).RowIds.Count);
    }

    [Fact]
    public void F03_Total_budget_caps_work_even_across_many_children()
    {
        var parents = Enumerable.Range(1, 100).Select(n => Row(n, 1, 0, 1000));
        var children = Enumerable.Range(101, 202).Select(n => Row(n, 2, n, 20));
        var result = CorrelationEngine.Build([.. parents, .. children], endpointError: TimeSpan.Zero);
        Assert.Equal(20_000, result.Links.Sum(link => link.StrictCandidates.Count));
        Assert.Equal(200, result.Links.Count(link => link.Status == "ambiguous"));
        Assert.Equal(2, result.Links.Count(link => link.Reason == "candidateLimit"));
        Assert.All(result.Links, link => Assert.Null(link.ParentId));
    }

    [Fact]
    public void F03_Indexed_candidates_match_full_scan_even_with_clock_error_and_shorter_later_intervals()
    {
        var random = new Random(29047);
        foreach (var error in new[] { TimeSpan.Zero, TimeSpan.FromTicks(55_001), TimeSpan.MaxValue })
        {
            var parents = Enumerable.Range(1, 60).Select(n =>
                Row(n, 1, n % 17 == 0 ? null : random.Next(100), n % 19 == 0 ? null : random.Next(150),
                    n % 10 == 0 ? 1 : 0)).ToList();
            var children = Enumerable.Range(61, 40).Select(n => Row(n, 2, random.Next(100), random.Next(1, 150))).ToList();
            var result = CorrelationEngine.Build([.. parents, .. children], endpointError: error);
            var allowance = 2 * (Int128)error.Ticks;
            foreach (var child in children)
            {
                var strict = new HashSet<Guid>();
                var uncertain = new HashSet<Guid>();
                foreach (var parent in parents.Where(p => p.Mode == 0 && p.DurationMs != 0))
                {
                    if (parent.StartedAt is null)
                    {
                        uncertain.Add(parent.Id);
                        continue;
                    }

                    var before = (child.StartedAt!.Value - parent.StartedAt.Value).Ticks;
                    if (before < -allowance) continue;
                    if (parent.DurationMs is null)
                    {
                        uncertain.Add(parent.Id);
                        continue;
                    }
                    var after = (parent.DurationMs.Value - child.DurationMs!.Value) * TimeSpan.TicksPerMillisecond - before;
                    if (before > allowance && after > allowance) strict.Add(parent.Id);
                    else if (before >= -allowance && after >= -allowance) uncertain.Add(parent.Id);
                }

                var link = Link(result, child);
                Assert.Equal(strict.Order(), link.StrictCandidates.Order());
                Assert.Equal(uncertain.Order(), link.UncertainCandidates.Order());
                Guid? expected = strict.Count == 1 && uncertain.Count == 0 ? strict.Single() : null;
                Assert.Equal(expected, link.ParentId);
            }
        }
    }

    [Fact]
    public void F06_Missing_starts_sort_by_creation_and_missing_creation_sorts_last()
    {
        var last = Row(1, 2, null, 40) with { CreatedAt = null };
        var earlier = Row(2, 5, null, 20) with { CreatedAt = Start.AddTicks(-1) };
        var later = Row(3, 2, null, null);
        var point = Row(4, 1, 0, 0);
        var same = point with { StartedAt = Start.ToOffset(TimeSpan.FromHours(3)) };
        var graph = CorrelationEngine.Build([last, later, earlier, same, point]);
        Assert.Equal(new[] { point, earlier, later, last }, graph.Rows);
        Assert.Equal(TimeSpan.Zero, graph.Rows[0].StartedAt!.Value.Offset);
        Assert.Empty(graph.ContestedIds);
        Assert.Null(graph.Metrics.SyncWindowMs);
        Assert.Equal(3, Assert.Single(graph.Metrics.Durations).Count);
    }

    [Fact]
    public void F01_Observed_requests_can_span_messages_without_merging_unknown_ids()
    {
        var first = Row(1, 1, 0, 10) with { RequestId = StepId };
        var other = Row(2, 1, 20, 10) with { RequestId = StepId, Message = "Update" };
        var missing = Row(3, 2, 30, 5) with { RequestId = Guid.Empty };
        var result = CorrelationEngine.Build([first, other, missing, Row(4, 2, 40, 10)]);
        Assert.Equal(1, result.Metrics.RequestCount);
        Assert.Equal(4, result.Operations.Count);
        Assert.Equal(2, result.Operations.Count(o => o.RequestId is null));
    }

    [Fact]
    public void F05_Empty_or_fully_quarantined_pages_have_no_clocks_or_invented_measurements()
    {
        var row = Row(1, 1, 5, 100);
        var empty = CorrelationEngine.Build([]);
        var contested = CorrelationEngine.Build([row, row with { HasException = true }]);
        foreach (var result in new[] { empty, contested })
        {
            Assert.Empty(result.Rows);
            Assert.Empty(result.Links);
            Assert.Empty(result.Operations);
            Assert.Null(result.Metrics.ExceptionCount);
            Assert.Null(result.Metrics.MaxDepth);
            Assert.Null(result.Metrics.SyncStart);
            Assert.Null(result.Metrics.SyncGapMs);
        }
        Assert.Equal(row.Id, Assert.Single(contested.ContestedIds));
        Assert.True(contested.Partial);
    }

    [Fact]
    public void F05_Sync_union_handles_nested_touching_and_submillisecond_intervals()
    {
        var parent = Row(1, 1, 0, 10) with { ConstructorStart = Start.AddHours(-1), ConstructorMs = 1800 };
        var nested = Row(2, 2, 1, 3);
        var touching = Row(3, 1, 10, 10);
        var last = Row(4, 1, 20, 5) with { StartedAt = Start.AddMilliseconds(20).AddTicks(1) };
        var result = CorrelationEngine.Build([nested, last, parent, touching]);
        Assert.Equal(25, result.Metrics.SyncCoveredMs);
        Assert.Equal(25.0001, result.Metrics.SyncWindowMs);
        Assert.Equal(0.0001, result.Metrics.SyncGapMs);
        Assert.Equal(10, Assert.Single(result.Metrics.Longest).DurationMs);
    }

    [Fact]
    public void F11_Repetition_requires_a_depth_increase_within_the_same_step()
    {
        var initial = Row(1, 3, 0, 5);
        var top = Row(2, 1, 10, 10);
        var other = Row(3, 2, 11, 5) with { StepId = Guid.NewGuid() };
        var nested = Row(4, 2, 12, 4);
        var separate = CorrelationEngine.Build([initial, top, other]);
        Assert.Empty(separate.Metrics.Repetitions);
        var increasing = CorrelationEngine.Build([initial, top, other, nested]);
        var finding = Assert.Single(increasing.Metrics.Repetitions);
        Assert.Contains(top.Id, finding.RowIds);
        Assert.Contains(nested.Id, finding.RowIds);
        Assert.DoesNotContain(other.Id, finding.RowIds);
    }
}
