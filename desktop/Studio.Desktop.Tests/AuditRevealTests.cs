using System.Text.Json;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed partial class DesktopSessionTests
{
    private static async Task<Guid> InspectForReveal(AuditJourney journey, string policy = "field")
    {
        journey.Api.ExtraRevealFields = true;
        await journey.Connect();
        await journey.Audit(new
        {
            op = "settings",
            settings = new { hidden = new[] { "account.creditlimit" }, visible = Array.Empty<string>(),
                reveal = policy, autoTrace = false }
        });
        var searchId = (await journey.Start()).GetProperty("searchId").GetGuid();
        await journey.Audit(new { op = "inspect", searchId, eventId = FirstEvent });
        return searchId;
    }

    private static Task<JsonElement> RevealEvent(AuditJourney journey, Guid searchId) =>
        journey.Call("audit", new { op = "revealAll", scope = journey.Scope, searchId, eventId = FirstEvent }, reveal:true);

    [Theory]
    [InlineData("WPF","field")]
    [InlineData("Avalonia","session")]
    [InlineData("Electron","field")]
    public async Task RevealAllChangesOnlyTheSelectedResponseAndHonoursPolicy(string host,string policy)
    {
        using var journey = new AuditJourney(host);
        var searchId = await InspectForReveal(journey,policy);
        var result = await RevealEvent(journey,searchId);
        Assert.Equal(2,journey.Api.DetailReads);
        var detail = result.GetProperty("detail");
        Assert.Equal(FirstEvent,detail.GetProperty("eventId").GetGuid());
        Assert.Equal(2,detail.GetProperty("revealedCount").GetInt32());
        var changes = detail.GetProperty("changes");
        Assert.Equal("First demo",Field(changes,"name").GetProperty("before").GetString());
        Assert.Equal("Second demo",Field(changes,"name").GetProperty("after").GetString());
        Assert.Equal(PrivateAuditValue,Field(changes,"emailaddress1").GetProperty("after").GetString());
        foreach (var field in new[] { "creditlimit", "new_secured", "new_unknown" })
        {
            Assert.Equal("Masked",Field(changes,field).GetProperty("after").GetString());
            Assert.False(Field(changes,field).GetProperty("canReveal").GetBoolean());
        }
        Assert.Equal("Truncated",Field(changes,"description").GetProperty("after").GetString());
        if (policy == "field")
        {
            Assert.Equal(2,journey.Confirmations.Count);
            Assert.Contains(journey.Confirmations,p => p.Contains("account.name"));
            Assert.Contains(journey.Confirmations,p => p.Contains("account.emailaddress1"));
        }
        else Assert.Contains("2",Assert.Single(journey.Confirmations));
        var refresh = await journey.Audit(new { op = "heartbeat" });
        Assert.Equal(0,refresh.GetProperty("detail").GetProperty("revealedCount").GetInt32());
        Assert.DoesNotContain("Second demo",refresh.GetRawText());
        var preview = await journey.Preview(searchId,FirstEvent);
        Assert.DoesNotContain("Second demo",preview.GetRawText());
        var before = journey.Confirmations.Count;
        await journey.Audit(new { op = "inspect", searchId, eventId = SecondEvent });
        await journey.Reveal(searchId,SecondEvent);
        Assert.Equal(before+1,journey.Confirmations.Count);
        var masked = await journey.Audit(new { op = "mask" });
        Assert.Equal(JsonValueKind.Null,masked.GetProperty("detail").ValueKind);
    }

    [Fact]
    public async Task RevealAllWorksWithOneEligibleFieldAndDoesNotCacheItAfterDenial()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        await journey.EnableFieldReveal();
        var searchId = (await journey.Start()).GetProperty("searchId").GetGuid();
        await journey.Audit(new { op = "inspect",searchId,eventId = FirstEvent });
        var original = await RevealEvent(journey,searchId);
        Assert.Equal(1,original.GetProperty("detail").GetProperty("revealedCount").GetInt32());
        Assert.Contains("account.emailaddress1",Assert.Single(journey.Confirmations));
        journey.Api.DenyDetail = true;
        var denied = await journey.Audit(new { op = "revealAll",searchId,eventId = FirstEvent });
        Assert.Equal("Unavailable",denied.GetProperty("detail").GetProperty("kind").GetString());
        Assert.Equal(0,denied.GetProperty("detail").GetProperty("revealedCount").GetInt32());
        Assert.Empty(denied.GetProperty("detail").GetProperty("changes").EnumerateArray());
    }

    [Fact]
    public async Task RevealAllDecliningTheLastFieldDoesNotReturnTheFirstApproval()
    {
        using var journey = new AuditJourney("WPF");
        var searchId = await InspectForReveal(journey);
        journey.AnswerReveal = _ => journey.Confirmations.Count == 1;
        var result = await journey.Audit(new { op = "revealAll",searchId,eventId = FirstEvent });
        Assert.Equal(2,journey.Confirmations.Count);
        Assert.Equal(1,journey.Api.DetailReads);
        Assert.Contains("cancelled",result.GetProperty("notice").GetString());
        Assert.Equal(0,result.GetProperty("detail").GetProperty("revealedCount").GetInt32());
        Assert.DoesNotContain("Second demo",result.GetRawText());
    }

    [Fact]
    public async Task RevealAllRevalidatesReadEligibilityAfterApproval()
    {
        using var journey = new AuditJourney("Avalonia");
        var searchId = await InspectForReveal(journey,"session");
        journey.AnswerReveal = _ => journey.Api.SecureName = true;
        var result = (await RevealEvent(journey,searchId)).GetProperty("detail");
        Assert.Equal(1,result.GetProperty("revealedCount").GetInt32());
        var name = Field(result.GetProperty("changes"),"name");
        Assert.Equal("Masked",name.GetProperty("after").GetString());
        Assert.False(name.GetProperty("canReveal").GetBoolean());
    }

    [Theory]
    [InlineData("never")]
    [InlineData("privacy")]
    [InlineData("other")]
    [InlineData("stale")]
    [InlineData("extra")]
    public async Task RevealAllRejectsIneligibleRequestsBeforeApprovalOrRead(string reason)
    {
        using var journey = new AuditJourney("Electron");
        var searchId = await InspectForReveal(journey,reason == "never" ? "never" : "session");
        var eventId = reason == "other" ? SecondEvent : FirstEvent;
        if (reason == "privacy")
        {
            var state = await journey.Audit(new { op = "privacy", enabled = true });
            eventId = state.GetProperty("events")[0].GetProperty("id").GetGuid();
            await journey.Audit(new { op = "inspect", searchId, eventId });
        }
        if (reason == "stale") searchId = Guid.NewGuid();
        var count = journey.Api.DetailReads;
        object request = reason == "extra" ? new { op = "revealAll",searchId,eventId, field = "creditlimit" }
            : new { op = "revealAll",searchId,eventId };
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(request));
        Assert.Empty(journey.Confirmations);
        Assert.Equal(count,journey.Api.DetailReads);
    }

    [Fact]
    public async Task RevealAllInterruptedByMaskDiscardsLateDetail()
    {
        using var journey = new AuditJourney("WPF");
        var searchId = await InspectForReveal(journey,"session");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        journey.Api.DelayDetail = release;
        var pending = RevealEvent(journey,searchId);
        await journey.Api.DetailStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var mask = journey.Audit(new { op = "mask" });
        release.SetResult();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(JsonValueKind.Null,(await mask).GetProperty("detail").ValueKind);
    }
}
