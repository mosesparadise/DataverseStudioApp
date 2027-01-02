using System.Globalization;
using Studio.Dataverse;

namespace Studio.Audit;

public sealed record Evidence(AuditEvent Event, AuditDetail? Detail);
public sealed record Anchor(DateTimeOffset At, Guid? EventId = null, bool Before = false);
public sealed record FieldPoint(string Text, string State, Guid? Source, AuditValue? Value);
public sealed record Comparison(string Field, string Left, string Right, string LeftState, string RightState,
    Guid? LeftSource, Guid? RightSource, string Outcome);

/// <summary>Input must be a single record and already projected under the current policy.</summary>
public static class AuditEvidence
{
    private static FieldPoint Gap(string state = "Unknown", Guid? id = null) => new(state,state,id,null);

    public static FieldPoint Point(AuditValue? value, Guid? source, string state = "Recorded") => value switch
    {
        null or { Kind: "unknown" } => Gap("Unknown",source),
        { Truncated: true } => Gap("Truncated",source),
        { Kind: "masked" } => Gap("Masked",source),
        { Kind: "null" } => new("Cleared",state,source,value),
        { Value: null } => Gap("Unknown",source),
        _ => new(value.Value,state,source,value)
    };

    private static bool? Equal(AuditValue? a, AuditValue? b)
    {
        if (a == null || b == null || a.Truncated || b.Truncated ||
            a.Kind is "masked" or "unknown" || b.Kind is "masked" or "unknown") return null;
        if (a.Kind == "null" || b.Kind == "null") return a.Kind == b.Kind;
        if (a.Kind != b.Kind || a.Value == null || b.Value == null) return null;
        if (a.Kind == "number")
            return decimal.TryParse(a.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out var left) &&
                   decimal.TryParse(b.Value,NumberStyles.Float,CultureInfo.InvariantCulture,out var right)
                   ? left == right : null;
        if (a.Kind == "lookup")
            return a.LookupTable != null && b.LookupTable != null &&
                   Guid.TryParse(a.Value,out var x) && Guid.TryParse(b.Value,out var y)
                ? x == y && a.LookupTable == b.LookupTable : null;
        return a.Value == b.Value;
    }

    public static Comparison Compare(string field, FieldPoint left, FieldPoint right) =>
        new(field,left.Text,right.Text,left.State,right.State,left.Source,right.Source,
            Equal(left.Value,right.Value) switch { true => "Unchanged", false => "Changed", _ => "Unknown" });

    public static FieldPoint At(IReadOnlyList<Evidence> input, string field, Anchor at, bool complete, bool recordedOnly)
    {
        if (input.Count == 0 || input.Select(x => (x.Event.Table,x.Event.RecordId)).Distinct().Count() != 1)
            return Gap();
        AuditChange? Change(Evidence row) => row.Detail?.Changes.FirstOrDefault(x => x.Field == field);
        var rows = input.OrderBy(x => x.Event.CreatedOn).ToArray();
        var exact = rows.Where(x => x.Event.CreatedOn == at.At &&
            (at.EventId == null || x.Event.AuditId == at.EventId)).ToArray();
        if (at.EventId != null && exact.Length != 1) return Gap();
        if (exact.Length > 1) return Gap("Ambiguous");
        if (exact is [var selected])
        {
            var id = selected.Event.AuditId;
            if (selected.Event.Operation == (at.Before ? 1 : 3)) return Gap("Not present",id);
            if (Change(selected) is {} delta) return Point(at.Before ? delta.OldValue : delta.NewValue,id);
            if (selected.Detail == null || selected.Event.Operation is 1 or 3) return Gap();
        }
        if (!complete || recordedOnly) return Gap();

        // A missing detail, lifecycle boundary or unordered tie breaks the interval.
        var groups = rows.GroupBy(x => x.Event.CreatedOn).ToArray();
        bool Barrier(Evidence row) => row.Event.Operation is 1 or 3 || row.Detail == null ||
            row.Detail.Partial || Change(row) != null;
        var prev = groups.LastOrDefault(g => g.Key < at.At && (g.Count() > 1 || g.Any(Barrier)));
        var next = groups.FirstOrDefault(g => g.Key > at.At && (g.Count() > 1 || g.Any(Barrier)));
        if (prev?.Count() > 1 || next?.Count() > 1 || exact.Length == 1 &&
            rows.Count(x => x.Event.CreatedOn == at.At) > 1) return Gap("Ambiguous");
        var prior = prev?.First();
        var later = next?.First();
        if (prior == null || prior.Detail == null || prior.Detail.Partial) return Gap();
        if (prior.Event.Operation == 3) return Gap("Not present",prior.Event.AuditId);
        var known = Change(prior)?.NewValue;
        if (later != null && (later.Event.Operation == 1 || later.Detail == null || later.Detail.Partial ||
            Equal(known,Change(later)?.OldValue) != true)) return Gap();
        return Point(known,prior.Event.AuditId,"Inferred");
    }
}
