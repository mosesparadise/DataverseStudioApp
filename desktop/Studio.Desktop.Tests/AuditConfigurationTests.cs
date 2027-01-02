using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed partial class DesktopSessionTests
{
    [Fact]
    public async Task TableAuditChangeIsVisibleWithoutARecordDetailGapOrAnUpdateLabel()
    {
        using var journey = new AuditJourney("WPF");
        var fixture = journey.Api.Configuration = new();
        await journey.Connect();
        var state = await journey.Audit(new
        {
            op = "start", query = new { table = "account", from = AuditDay, to = AuditDay.AddDays(1) }
        });
        var events = state.GetProperty("events");
        Assert.Equal(8, events.GetArrayLength());
        var change = Assert.Single(events.EnumerateArray(), e => e.GetProperty("action").GetInt32() == 102);
        Assert.Equal("Table auditing changed", change.GetProperty("operation").GetString());
        Assert.True(change.GetProperty("tableAuditChange").GetBoolean());
        Assert.Equal(JsonValueKind.Null, change.GetProperty("recordId").ValueKind);
        var searchId = state.GetProperty("searchId").GetGuid();
        var eventId = change.GetProperty("id").GetGuid();
        var inspect = await journey.Audit(new { op = "inspect", searchId, eventId });
        Assert.Equal(0, inspect.GetProperty("unavailable").GetInt32());
        Assert.Empty(inspect.GetProperty("detail").GetProperty("changes").EnumerateArray());
        var preview = await journey.Preview(searchId, eventId);
        Assert.Contains("Table auditing changed", preview.GetProperty("report").GetString());
        Assert.Contains("Fields    Not applicable", preview.GetProperty("report").GetString());
        Assert.DoesNotContain("Update", preview.GetProperty("report").GetString());
        Assert.Equal(0, fixture.ConfigurationReads);
        Assert.Equal(1, fixture.Rechecks);

        var updates = await journey.Audit(new
        {
            op = "start", query = new { table = "account", from = AuditDay, to = AuditDay.AddDays(1), operation = 2 }
        });
        Assert.Equal(4, updates.GetProperty("events").GetArrayLength());
        Assert.All(updates.GetProperty("events").EnumerateArray(), e => Assert.Equal("Update", e.GetProperty("operation").GetString()));
    }

    [Theory]
    [InlineData(false, false, 6)]
    [InlineData(true, false, 1)]
    [InlineData(false, true, 5)]
    public async Task FieldScansExcludeTableAuditChangesButRetainRealGaps(bool deleted, bool denyOne, int matches)
    {
        using var journey = new AuditJourney("WPF");
        var fixture = journey.Api.Configuration = new() { DenyOne = denyOne };
        await journey.Connect();
        var query = new Dictionary<string, object>
        {
            ["table"] = "account", ["field"] = "creditlimit", ["from"] = AuditDay, ["to"] = AuditDay.AddDays(1)
        };
        if (deleted) query["operation"] = 3;
        var state = await journey.Audit(new { op = "start", query });
        Assert.Equal(matches, state.GetProperty("events").GetArrayLength());
        Assert.Equal(0, fixture.ConfigurationReads);
        Assert.Equal(7, fixture.RecordReads);
        Assert.Equal(denyOne ? 6 : 7, state.GetProperty("checked").GetInt32());
        Assert.Equal(denyOne ? 1 : 0, state.GetProperty("unavailable").GetInt32());
        Assert.Equal(0, state.GetProperty("pending").GetInt32());
        Assert.False(state.GetProperty("more").GetBoolean());
    }

    [Fact]
    public async Task PrivateTransactionPreservesBothUpdatesButWithholdsBothRecordIdentities()
    {
        using var journey = new AuditJourney("WPF");
        journey.Api.Configuration = new();
        await journey.Connect();
        var request = new { op = "start", query = new { table = "account", from = AuditDay, to = AuditDay.AddDays(1) } };
        var initial = await journey.Audit(request);
        var original = Group(initial);
        var records = original.Select(e => e.GetProperty("recordId").GetGuid()).Distinct().ToArray();
        Assert.Equal(2, records.Length);
        Assert.Equal(AuditTransaction, original[0].GetProperty("transactionId").GetGuid());

        CheckPrivate(await journey.Audit(new { op = "privacy", enabled = true }));
        CheckPrivate(await journey.Audit(request));

        static JsonElement[] Group(JsonElement state) => state.GetProperty("events").EnumerateArray()
            .Where(e => e.GetProperty("transactionId").ValueKind == JsonValueKind.String).ToArray();

        void CheckPrivate(JsonElement state)
        {
            Assert.True(state.GetProperty("privacy").GetBoolean());
            var group = Group(state);
            Assert.Equal(2, group.Length);
            var tx = Assert.Single(group.Select(e => e.GetProperty("transactionId").GetGuid()).Distinct());
            Assert.NotEqual(Guid.Empty, tx);
            Assert.NotEqual(AuditTransaction, tx);
            Assert.All(group, e => Assert.Equal(JsonValueKind.Null, e.GetProperty("recordId").ValueKind));
            foreach (var id in records.Append(AuditTransaction)) Assert.DoesNotContain(id.ToString(), state.GetRawText());
        }
    }

    // One table-level operation 2, two creates, four updates (one on another field), one delete.
    private sealed class ConfigurationEvents
    {
        private readonly Guid[] ids = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();
        private readonly Guid other = Guid.NewGuid();
        public bool DenyOne { get; init; }
        public int ConfigurationReads { get; private set; }
        public int RecordReads { get; private set; }
        public int Rechecks { get; private set; }

        public HttpResponseMessage Respond(string path)
        {
            static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK)
                { Content = JsonContent.Create(data, options: JsonSerializerOptions.Default) };
            var rows = ids.Select((id, i) => new
            {
                auditid = id, createdon = AuditDay.AddHours(i+1), objecttypecode = "account",
                _objectid_value = i switch { 0 => Guid.Empty, 1 or 3 or 5 => AuditAccount, _ => other },
                transactionid = i is 3 or 4 ? AuditTransaction : (Guid?)null,
                operation = i switch { 1 or 2 => 1, 7 => 3, _ => 2 },
                action = i switch { 0 => 102, 1 or 2 => 1, 7 => 3, _ => 2 }
            }).ToArray();
            if (path.Contains("audits?"))
                return Json(new { value = rows.Where(r => !path.Contains("operation eq 2") || r.operation == 2) });
            var index = Array.FindIndex(ids, id => path.Contains(id.ToString()));
            Assert.InRange(index, 0, 7);
            if (path.Contains("?$select="))
            {
                Rechecks++;
                return Json(rows[index]);
            }
            Assert.EndsWith("RetrieveAuditDetails", path);
            if (index == 0) ConfigurationReads++;
            else RecordReads++;
            if (index == 0 || index == 3 && DenyOne) return new(HttpStatusCode.Forbidden);
            return Json(new { AuditDetail = new Dictionary<string, object>
            {
                ["@odata.type"] = "#Microsoft.Dynamics.CRM.AttributeAuditDetail",
                [index == 7 ? "OldValue" : "NewValue"] = new Dictionary<string,int>
                    { [index == 6 ? "otherfield" : "creditlimit"] = 100 }
            }});
        }
    }
}
