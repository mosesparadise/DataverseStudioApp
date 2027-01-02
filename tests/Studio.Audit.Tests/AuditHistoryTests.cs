using Studio.Dataverse;
using Xunit;

namespace Studio.Audit.Tests;

public class AuditHistoryTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static Evidence Change(int hour,string? old,string? value,int operation = 2) =>
        new(new(Guid.NewGuid(),DateTimeOffset.UnixEpoch.AddHours(hour),"account",Id,null,null,operation,operation,null),
            new("AttributeAuditDetail",[new("counter",old == null ? null : new("number",old),
                value == null ? null : new("number",value))]));

    [Fact]
    public void Deleted_search_stops_at_recreation_and_same_time_ambiguity()
    {
        var deleted = Change(5,null,null,3).Event;
        var updated = Change(3,"10","20").Event;
        var first = Change(1,"4","9").Event;
        var created = Change(2,null,"10",1).Event;
        var from = new HashSet<Guid> { first.AuditId,updated.AuditId };
        Guid? Match(params AuditEvent[] events) => AuditHistory.Deletions(events,from,null).GetValueOrDefault(deleted.AuditId);
        Assert.Equal(updated.AuditId,Match(first,deleted,updated,created));
        Assert.Equal(Guid.Empty,Match(first,created,deleted));
        Assert.Equal(Guid.Empty,Match(deleted,updated with { CreatedOn = deleted.CreatedOn }));
        Assert.Equal(Guid.Empty,Match(deleted,updated with { RecordId = Guid.NewGuid() }));
        Assert.Equal(Guid.Empty,Match(deleted,updated with { Operation = 4 }));
    }

    [Fact]
    public void Field_return_needs_ordered_consistent_evidence()
    {
        var first = Change(1,"5000","9000");
        var second = Change(3,"9000","5000");
        bool Returns(bool complete,params Evidence[] rows) =>
            AuditHistory.Lifecycle(rows,"counter",complete).Any(x => x.Note.Contains("Return"));
        Assert.True(Returns(true,first,second));
        Assert.False(Returns(false,first,second));
        Assert.False(Returns(true,first,Change(1,"9000","5000")));
        Assert.False(Returns(true,first,Change(3,"9001","5000")));
        Assert.False(Returns(true,first,Change(2,null,null,3),second));
        Assert.False(Returns(true,first,Change(2,null,null) with { Detail = null },second));
    }
}
