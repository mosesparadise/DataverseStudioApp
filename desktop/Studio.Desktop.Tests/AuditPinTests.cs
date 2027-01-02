using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed partial class DesktopSessionTests
{
    // AE32-01. The creation contains an extra field outside the two selected updates.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Comparison_pin_preserves_filter_and_records_its_rechecked_scope(bool changedOnly)
    {
        using var journey = new AuditJourney("WPF");
        journey.Api.IncludeCreation = true;
        await journey.Connect();
        var searchId = (await journey.Start()).GetProperty("searchId").GetGuid();
        var request = new { op = "compare", searchId, eventId = SecondEvent, mode = "events",
            leftId = FirstEvent, rightId = SecondEvent, beforeLeft = true, beforeRight = false, recordedOnly = true };
        var active = await journey.Audit(request);
        Assert.Equal(3,active.GetProperty("comparison").GetArrayLength());
        var result = await journey.Audit(new { op = "pinComparison", searchId, changedOnly });
        CheckPin(result,false);
        // A later comparison and inspection must not silently replace the pin.
        CheckPin(await journey.Audit(request with { beforeLeft = false }),false);
        CheckPin(await journey.Audit(new { op = "inspect", searchId, eventId = FirstEvent }),false);
        var saved = await journey.Save(searchId,FirstEvent,SecondEvent);
        var caseId = saved.GetProperty("cases")[0].GetProperty("id").GetGuid();
        await journey.Restart();
        journey.Api.IncludeCreation = true;
        var reopened = await journey.Audit(new { op = "reopen", caseId });
        Assert.Equal(2,journey.Api.ByIdReads);
        CheckPin(reopened,true);
        var masked = await journey.Audit(new { op = "privacy", enabled = true });
        Assert.Equal(JsonValueKind.Null,masked.GetProperty("pinnedComparison").ValueKind);
        Assert.DoesNotContain(FirstEvent.ToString(),masked.GetRawText());

        void CheckPin(JsonElement state,bool rechecked)
        {
            var pin = state.GetProperty("pinnedComparison");
            Assert.Equal(changedOnly,pin.GetProperty("changedOnly").GetBoolean());
            Assert.True(pin.GetProperty("recordedOnly").GetBoolean());
            Assert.Equal(rechecked,pin.GetProperty("rechecked").GetBoolean());
            var ids = pin.GetProperty("eventIds").EnumerateArray().Select(x => x.GetGuid()).ToArray();
            Assert.Equal(2,ids.Length);
            Assert.Contains(FirstEvent,ids);
            Assert.Contains(SecondEvent,ids);
            var fields = pin.GetProperty("fields");
            Assert.Equal(rechecked ? 2 : 3,fields.GetArrayLength());
            Assert.Equal("Unknown",Field(fields,"emailaddress1").GetProperty("outcome").GetString());
            var delta = Assert.Single(fields.EnumerateArray(),f => f.GetProperty("outcome").GetString() == "Changed");
            Assert.Equal("creditlimit",delta.GetProperty("field").GetString());
            Assert.Equal("11",delta.GetProperty("left").GetString());
            Assert.Equal("33",delta.GetProperty("right").GetString());
            Assert.Equal(FirstEvent,delta.GetProperty("leftSource").GetGuid());
            Assert.Equal(SecondEvent,delta.GetProperty("rightSource").GetGuid());
        }
    }

    [Fact]
    public async Task Comparison_pin_withholds_denied_values_on_inspect_and_reopen()
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var searchId = (await journey.Start()).GetProperty("searchId").GetGuid();
        await journey.Audit(new { op = "compare",searchId,eventId = FirstEvent,mode = "events",
            leftId = FirstEvent,rightId = SecondEvent,recordedOnly = true });
        await Assert.ThrowsAsync<DesktopError>(() => journey.Audit(new { op = "pinComparison",searchId,changedOnly = "false" }));
        await journey.Audit(new { op = "pinComparison",searchId,changedOnly = true });
        var saved = await journey.Save(searchId,FirstEvent,SecondEvent);
        var caseId = saved.GetProperty("cases")[0].GetProperty("id").GetGuid();
        journey.Api.DenyDetail = true;
        var denied = await journey.Audit(new { op = "inspect",searchId,eventId = FirstEvent });
        Assert.Equal(JsonValueKind.Null,denied.GetProperty("pinnedComparison").ValueKind);
        Assert.Equal(JsonValueKind.Null,denied.GetProperty("comparison").ValueKind);
        var reopened = await journey.Audit(new { op = "reopen",caseId });
        Assert.Equal(2,reopened.GetProperty("unavailable").GetInt32());
        Assert.Empty(reopened.GetProperty("pinnedComparison").GetProperty("fields").EnumerateArray());
        Assert.Empty(reopened.GetProperty("comparison").EnumerateArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_explicitly_pinned_comparison_survives_inspection_and_reopening(bool pin)
    {
        using var journey = new AuditJourney("WPF");
        await journey.Connect();
        var original = await journey.Start();
        var searchId = original.GetProperty("searchId").GetGuid();
        await journey.Audit(new { op = "compare",searchId,eventId = FirstEvent,mode = "events",
            leftId = FirstEvent,rightId = SecondEvent,recordedOnly = true });
        if (pin) await journey.Audit(new { op = "pinComparison",searchId });
        await journey.Audit(new { op = "inspect",searchId,eventId = SecondEvent });
        var saved = await journey.Save(searchId,FirstEvent,SecondEvent);
        var caseId = saved.GetProperty("cases")[0].GetProperty("id").GetGuid();
        if (pin)
        {
            // Emulate a legacy case in this test's isolated vault, before ChangedOnly was introduced.
            var file = Assert.Single(journey.Folder.GetFiles("*.bin"));
            var binding = Convert.FromHexString(Path.GetFileNameWithoutExtension(file.Name));
            var payload = ProtectedData.Unprotect(File.ReadAllBytes(file.FullName),binding,DataProtectionScope.CurrentUser);
            try
            {
                var vault = JsonNode.Parse(payload)!;
                var plan = vault["Items"]![0]!["Compare"]!.AsObject();
                Assert.DoesNotContain("Fields",plan.Select(x => x.Key));
                Assert.True(plan.Remove("ChangedOnly"));
                var legacy = JsonSerializer.SerializeToUtf8Bytes(vault);
                try { File.WriteAllBytes(file.FullName,ProtectedData.Protect(legacy,binding,DataProtectionScope.CurrentUser)); }
                finally { CryptographicOperations.ZeroMemory(legacy); }
            }
            finally { CryptographicOperations.ZeroMemory(payload); }
        }
        await journey.Restart();
        var reopened = await journey.Audit(new { op = "reopen",caseId });
        Assert.Equal(AuditAccount,reopened.GetProperty("restoredQuery").GetProperty("recordId").GetGuid());
        Assert.Equal(2,reopened.GetProperty("sharedEvidence").GetProperty("snapshots").GetArrayLength());
        Assert.Equal(pin,reopened.GetProperty("restoredComparison").ValueKind == JsonValueKind.Object);
        Assert.Equal(pin,reopened.GetProperty("comparison").ValueKind == JsonValueKind.Array);
        Assert.Equal(pin,reopened.GetProperty("pinnedComparison").ValueKind == JsonValueKind.Object);
        if (pin) Assert.False(reopened.GetProperty("pinnedComparison").GetProperty("changedOnly").GetBoolean());
        var fresh = await journey.Start();
        Assert.DoesNotContain(PrivateNote,fresh.GetRawText());
        Assert.Equal(JsonValueKind.Null,fresh.GetProperty("sharedEvidence").ValueKind);
    }
}
