using Studio.Dataverse;
using Xunit;

namespace Studio.Audit.Tests;

public sealed class EvidenceTests
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UnixEpoch;
    private static readonly Guid Record = Guid.NewGuid();
    private static readonly AuditTable Table = new("account","accounts","accountid","name",true,
        [new("count","Integer",false,true,true),new("emailaddress1","String",false,true,true),
         new("custom","String",false,true,true),new("secret","String",true,true,true)]);
    private static Evidence Row(int hour, string? before, string? after, int operation = 2) =>
        new(new(Guid.NewGuid(),Start.AddHours(hour),"account",Record,null,null,operation,operation,null),
            new("attribute",[new("count",before == null ? null : new("number",before),
                after == null ? null : new("number",after))]));
    private static FieldPoint At(Evidence[] history, int hour, bool recorded = false, bool complete = true) =>
        AuditEvidence.At(history,"count",new(Start.AddHours(hour)),complete,recorded);

    [Fact]
    public void Denies_unknown_secured_and_personal_data_even_when_a_rule_permits_text()
    {
        var sample = new AuditValue("string","private@example.invalid");
        foreach (var field in new[]{"secret","missing","custom","emailaddress1","count"})
            Assert.False(AuditPrivacy.Permitted(Table,field,sample,true));
        Assert.False(AuditPrivacy.Permitted(Table,"custom",new("string","approved"),false));
        Assert.True(AuditPrivacy.Permitted(Table,"custom",new("string","approved"),true));
        Assert.False(AuditPrivacy.Permitted(null,"count",new("number","2"),true));
        Assert.True(AuditPrivacy.Permitted(Table,"count",new("number","2"),false));
    }

    [Fact]
    public void Inference_needs_coverage_and_never_survives_a_gap_conflict_or_recreation()
    {
        var first = Row(9,"1","25000");
        var next = Row(15,"25000.0","4");
        Assert.Equal("Recorded",At([first,next],9).State);
        var middle = At([first,next],13);
        Assert.Equal("Inferred",middle.State);
        Assert.Equal(first.Event.AuditId,middle.Source);
        Assert.Equal("Unknown",At([first,next],13,true).State);
        Assert.Equal("Unknown",At([first,next],13,complete:false).State);
        Assert.Equal("Unknown",At([first,Row(15,"33","4")],13).State);
        Assert.Equal("Unknown",At([first,new(Row(11,"1","2").Event,null),next],13).State);
        Assert.Equal("Not present",At([first,Row(10,"25000",null,3),Row(14,null,"20",1)],13).State);
        Assert.Equal("Ambiguous",At([first,Row(9,"1","2")],9).State);
    }

    [Fact]
    public void Missing_cleared_truncated_and_masked_are_distinct()
    {
        var original = Row(9,"1",null);
        FieldPoint Point(AuditValue? value) => At([original with {
            Detail = new("attribute",[new("count",null,value)]) }],9);
        Assert.Equal("Unknown",Point(null).State);
        Assert.Equal("Cleared",Point(new("null",null)).Text);
        Assert.Equal("Truncated",Point(new("string","partial",Truncated:true)).State);
        var masked = Point(new("masked",null));
        Assert.Equal("Masked",masked.State);
        Assert.Equal("Unknown",AuditEvidence.Compare("count",masked,masked).Outcome);
    }
}
