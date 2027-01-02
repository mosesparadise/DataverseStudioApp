using Studio.Dataverse;

namespace Studio.Audit;

public sealed record Transition(AuditEvent Event, string Before, string After, string Note);

public static class AuditHistory
{
    // Re-evaluate when another page arrives. Tied events do not establish a lifetime boundary order.
    public static Dictionary<Guid,Guid> Deletions(IEnumerable<AuditEvent> candidates,ISet<Guid> permitted,Guid? actor)
    {
        var result = new Dictionary<Guid,Guid>();
        foreach (var record in candidates.Where(e => e.RecordId.HasValue && e.Table != null)
                     .GroupBy(e => (e.Table,e.RecordId)))
        {
            Guid? evidence = null;
            foreach (var instant in record.GroupBy(e => e.CreatedOn).OrderBy(g => g.Key))
            {
                if (instant.Count() != 1) { evidence = null; continue; }
                var row = instant.Single();
                if (row.Operation == 1) evidence = null;
                if (row.Operation is 1 or 2 or 3 && permitted.Contains(row.AuditId)) evidence = row.AuditId;
                if (row.Operation == 3)
                {
                    if (evidence.HasValue && (actor == null || row.ActorId == actor)) result[row.AuditId] = evidence.Value;
                    evidence = null;
                }
            }
        }
        return result;
    }

    public static IEnumerable<Transition> Lifecycle(IReadOnlyList<Evidence> rows,string field,bool complete)
    {
        var prior = new List<FieldPoint>();
        DateTimeOffset? last = null;
        if (rows.Select(r => (r.Event.Table,r.Event.RecordId)).Distinct().Count() > 1) yield break;
        foreach (var group in rows.GroupBy(r => r.Event.CreatedOn).OrderBy(g => g.Key))
        foreach (var row in group)
        {
            var change = row.Detail?.Changes.FirstOrDefault(c => c.Field == field);
            var blocked = !complete || group.Count() > 1 || row.Detail is not { Partial:false } ||
                row.Event.Operation is 1 or 3;
            if (blocked) { prior.Clear(); last = null; }
            if (change == null && row.Event.Operation is not (1 or 3) && row.Detail is {Partial:false}) continue;
            var from = AuditEvidence.Point(change?.OldValue,row.Event.AuditId);
            var to = AuditEvidence.Point(change?.NewValue,row.Event.AuditId);
            bool Equal(FieldPoint a,FieldPoint b) => AuditEvidence.Compare(field,a,b).Outcome == "Unchanged";
            var note = row.Event.Operation switch
            {
                3 => "Recorded deletion", 1 => "Recorded creation",
                _ when blocked => "Incomplete or unordered interval",
                _ => "Recorded change"
            };
            if (!blocked && from.Value != null && to.Value != null)
            {
                if (prior.Count > 0 && !Equal(prior[^1],from))
                {
                    prior.Clear(); last = null; note = "Conflicting evidence";
                }
                if (!Equal(from,to) && prior.Any(p => Equal(p,to))) note = "Return to an earlier recorded value";
                if (last.HasValue) note += $" · No recorded changes for {group.Key-last.Value:g}";
                prior.Add(from);
                prior.Add(to);
                last = group.Key;
            }
            else { prior.Clear(); last = null; }
            yield return new(row.Event,from.Text,to.Text,note);
        }
    }
}
