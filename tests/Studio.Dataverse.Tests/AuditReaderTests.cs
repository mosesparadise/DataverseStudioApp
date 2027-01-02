using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Studio.Dataverse.Tests;

public class AuditReaderTests
{
    private const string Api = "https://nimbus.api.crm4.dynamics.com/api/data/v9.2/";
    private static readonly Guid Org = Guid.NewGuid(), User = Guid.NewGuid(), Record = Guid.NewGuid(), Actor = Guid.NewGuid();
    private static readonly DataverseEnvironment Environment = new(Guid.NewGuid(), Org, "test", "Lab",
        new("https://nimbus.crm4.dynamics.com"), new("https://nimbus.api.crm4.dynamics.com"));
    private static readonly VerifiedEnvironment Scope = new(Environment, User, "unknown");
    private static readonly DateTimeOffset Start = DateTimeOffset.Parse("2026-04-01T00:00:00+02:00");
    private static readonly AuditQuery Query = new(Start, Start.AddDays(1), "account", Record, Actor, 2, Guid.NewGuid(), 25);
    private static readonly AuditEvent Row = new(Guid.NewGuid(), Start, "account", Record, Actor, null, 2, 2, Query.TransactionId);
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task DesktopFallbackRequiresVerifiedCallerAndReadableAuditSummaries()
    {
        using var http = new Script(Identity(), new(HttpStatusCode.Forbidden), Json(new { value = new[] { new { auditid = Row.AuditId } } }),
            Identity(), new(HttpStatusCode.Forbidden), new(HttpStatusCode.Forbidden),
            Identity(), new(HttpStatusCode.Unauthorized), Identity(org: Guid.NewGuid()));
        var client = new DataverseClient(http.Client);
        var verified = await client.VerifyDesktopAsync(Environment, "token", true, Ct);
        Assert.False(verified.TraceAccess);
        Assert.Equal(User, verified.UserId);
        Assert.Equal(Api + "audits?$select=auditid&$top=1", http.Requests[2].Uri);
        await Fails("forbidden", client.VerifyDesktopAsync(Environment, "token", true, Ct));
        await Fails("unauthorized", client.VerifyDesktopAsync(Environment, "token", false, Ct));
        await Fails("organization_mismatch", client.VerifyDesktopAsync(Environment, "token", false, Ct));
        Assert.Equal(9, http.Requests.Count);
    }

    [Fact]
    public async Task TraceOnlyCallerDoesNotNeedAuditPermissions()
    {
        using var http = new Script(Identity(), Json(new { value = Array.Empty<object>() }));
        var verified = await new DataverseClient(http.Client).VerifyDesktopAsync(Environment, "token", false, Ct);
        Assert.True(verified.TraceAccess);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task IntervalRetainsUtcTicksAndIncludesTheLastTickBeforeTheExclusiveEnd()
    {
        using var http = new Script(Identity(), Page(), Identity(), Page());
        var client = new DataverseClient(http.Client);
        var interval = Query with { From = Start.AddSeconds(-10).AddTicks(1234567), To = Start.AddTicks(1) };
        var result = await client.AuditPageAsync(Scope, "token", interval, null, Ct);
        Assert.Equal(Row, Assert.Single(result.Rows));
        Assert.Contains("createdon ge 2026-03-31T21:59:50.1234567Z and createdon lt 2026-03-31T22:00:00.0000001Z",
            Uri.UnescapeDataString(http.Requests[1].Uri));
        await Fails("invalid_response", client.AuditPageAsync(Scope, "token", interval with { To = Start }, null, Ct));
    }

    [Fact]
    public async Task SummaryIsBoundedAndDoesNotReadAnyTextOrFieldChanges()
    {
        using var http = new Script(Identity(), Page());
        var result = await new DataverseClient(http.Client).AuditPageAsync(Scope, "token", Query, null, Ct);
        Assert.Equal(Row, Assert.Single(result.Rows));
        Assert.Null(result.Next);
        var request = http.Requests[1];
        Assert.Equal("odata.maxpagesize=25", request.Prefer);
        var url = Uri.UnescapeDataString(request.Uri);
        Assert.StartsWith(Api + "audits?$select=auditid,createdon,objecttypecode,_objectid_value,_userid_value,_callinguserid_value,operation,action,transactionid&", url);
        Assert.Contains("createdon ge 2026-03-31T22:00:00Z and createdon lt 2026-04-01T22:00:00Z", url);
        Assert.Contains("objecttypecode eq 'account'", url);
        Assert.Contains($"_objectid_value eq {Record:D}", url);
        Assert.Contains($"_userid_value eq {Actor:D}", url);
        Assert.Contains("operation eq 2", url);
        Assert.Contains($"transactionid eq {Query.TransactionId:D}", url);
        Assert.Contains("$orderby=createdon desc,auditid desc", url);
        Assert.DoesNotContain("changedata", url);
    }

    [Fact]
    public async Task TableAuditChangeIsSummaryOnlyAndStillVerifiesTheCaller()
    {
        using var http = new Script(Identity(), Json(new
        {
            auditid = Row.AuditId, createdon = Start, objecttypecode = "account", _objectid_value = Guid.Empty,
            operation = 2, action = 102
        }), Identity(), Identity(user: Guid.NewGuid()));
        var client = new DataverseClient(http.Client);
        var tableEvent = await client.AuditByIdAsync(Scope, "token", Row.AuditId, Ct);
        Assert.Equal(2, tableEvent.Operation);
        Assert.Equal(102, tableEvent.Action);
        Assert.Null(tableEvent.RecordId);
        var wire = JsonSerializer.SerializeToElement(tableEvent, JsonSerializerOptions.Web);
        Assert.False(wire.TryGetProperty("isTableAuditChange", out _));
        Assert.False(wire.TryGetProperty("operationLabel", out _));
        var detail = await client.AuditDetailAsync(Scope, "token", tableEvent, Ct);
        Assert.Empty(detail.Changes);
        Assert.False(detail.Partial);
        Assert.Equal("Table auditing changed", detail.Kind);
        await Fails("user_mismatch", client.AuditDetailAsync(Scope, "token", tableEvent, Ct));
        Assert.Equal(4, http.Requests.Count);
        Assert.DoesNotContain(http.Requests, request => request.Uri.Contains("RetrieveAuditDetails"));
    }

    [Fact]
    public async Task ReopenUsesOnlyBoundIdAndRejectsUnexpectedEventAndCaller()
    {
        using var http = new Script(Identity(), Json(new { auditid = Row.AuditId, createdon = Start, operation = 3, action = 3,
                transactionid = Guid.Empty }),
            Identity(), Json(new { auditid = Guid.NewGuid(), createdon = Start, operation = 3, action = 3 }),
            Identity(user: Guid.NewGuid()), Identity(), new(HttpStatusCode.NotFound));
        var client = new DataverseClient(http.Client);
        var deleted = await client.AuditByIdAsync(Scope, "token", Row.AuditId, Ct);
        Assert.Equal(3, deleted.Operation);
        Assert.Null(deleted.TransactionId);
        Assert.StartsWith(Api + $"audits({Row.AuditId:D})?$select=auditid,", http.Requests[1].Uri);
        await Fails("invalid_response", client.AuditByIdAsync(Scope, "token", Row.AuditId, Ct));
        await Fails("user_mismatch", client.AuditByIdAsync(Scope, "token", Row.AuditId, Ct));
        await Fails("not_found", client.AuditByIdAsync(Scope, "token", Row.AuditId, Ct));
    }

    [Fact]
    public async Task SummaryCannotReadWidenedQueriesOrUnexpectedRecords()
    {
        using var http = new Script(Identity(), Page(record: Guid.NewGuid()), Identity(), Page(Api + "audits?$skiptoken=1"),
            Identity(), Page("https://example.invalid/api/data/v9.2/audits?$skiptoken=2"));
        var client = new DataverseClient(http.Client);
        foreach (var invalid in new[]
        {
            Query with { Table = "account' or true" }, Query with { To = Start.AddDays(32) },
            Query with { PageSize = 251 }, Query with { To = Start }, Query with { Table = null },
            Query with { Operation = 0 }, Query with { TransactionId = Guid.Empty }
        })
            await Fails("invalid_query", client.AuditPageAsync(Scope, "token", invalid, null, Ct));
        Assert.Empty(http.Requests);
        await Fails("invalid_response", client.AuditPageAsync(Scope, "token", Query, null, Ct));
        await Fails("invalid_continuation", client.AuditPageAsync(Scope, "token", Query, null, Ct));
        await Fails("invalid_continuation", client.AuditPageAsync(Scope, "token", Query, null, Ct));
    }

    [Fact]
    public async Task PagingKeepsOriginalOpaqueTokenAndRejectsChangesAndLoops()
    {
        using var first = new Script(Identity(), Page());
        await new DataverseClient(first.Client).AuditPageAsync(Scope, "token", Query, null, Ct);
        var next = first.Requests[1].Uri + "&$skiptoken=%3Ccookie%20key=%22%25%22%2F%3E";
        using var http = new Script(Identity(), Page(next), Identity(), Page(next));
        var client = new DataverseClient(http.Client);
        var cursor = (await client.AuditPageAsync(Scope, "token", Query, null, Ct)).Next;
        Assert.NotNull(cursor);
        Assert.DoesNotContain("cookie", JsonSerializer.Serialize(cursor));
        await Fails("invalid_continuation", client.AuditPageAsync(Scope with { UserId = Guid.NewGuid() }, "token", Query, cursor, Ct));
        await Fails("invalid_continuation", client.AuditPageAsync(Scope, "token", Query with { Table = "contact" }, cursor, Ct));
        Assert.Equal(2, http.Requests.Count);
        await Fails("invalid_continuation", client.AuditPageAsync(Scope, "token", Query, cursor, Ct));
        Assert.Equal(next, http.Requests[3].Uri);
        Assert.Equal(http.Requests[1].Prefer, http.Requests[3].Prefer);
    }

    [Fact]
    public async Task DetailUsesBoundFunctionAndDoesNotInventMissingSides()
    {
        using var http = new Script(Identity(), Json(new
        {
            AuditDetail = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#Microsoft.Dynamics.CRM.AttributeAuditDetail",
                ["OldValue"] = new { creditlimit = 10, confidential = "personal…" },
                ["NewValue"] = new Dictionary<string, object?>
                {
                    ["creditlimit"] = null,
                    ["_ownerid_value"] = Actor,
                    ["_ownerid_value@Microsoft.Dynamics.CRM.lookuplogicalname"] = "team",
                    ["_ownerid_value@OData.Community.Display.V1.FormattedValue"] = "confidential owner"
                }
            }
        }));
        var detail = await new DataverseClient(http.Client).AuditDetailAsync(Scope, "token", Row, Ct);
        Assert.Equal(Api + $"audits({Row.AuditId:D})/Microsoft.Dynamics.CRM.RetrieveAuditDetails", http.Requests[1].Uri);
        Assert.Contains("Microsoft.Dynamics.CRM.lookuplogicalname", http.Requests[1].Prefer);
        Assert.Equal("AttributeAuditDetail", detail.Kind);
        var changes = detail.Changes.ToDictionary(x => x.Field);
        Assert.Equal(3, changes.Count);
        Assert.Equal(new AuditValue("number", "10"), changes["creditlimit"].OldValue);
        Assert.Equal(new AuditValue("null", null), changes["creditlimit"].NewValue);
        Assert.True(changes["confidential"].OldValue!.Truncated);
        Assert.Null(changes["confidential"].NewValue);
        Assert.Null(changes["ownerid"].OldValue);
        Assert.Equal(new AuditValue("lookup", Actor.ToString(), "confidential owner", "team"), changes["ownerid"].NewValue);
        Assert.DoesNotContain("confidential owner", changes["ownerid"].ToString());
        Assert.DoesNotContain("personal", changes["confidential"].OldValue!.ToString());
    }

    [Fact]
    public async Task DistinguishesUnusableDetailFromEmptyFieldSet()
    {
        HttpResponseMessage Detail(string kind) => Json(new
        {
            AuditDetail = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#Microsoft.Dynamics.CRM." + kind,
                ["InvalidNewValueAttributes"] = new[] { "name" },
                ["NewValue"] = new { name = "not valid" }
            }
        });
        using var http = new Script(Identity(), Detail("AttributeAuditDetail"), Identity(), Detail("ShareAuditDetail"),
            Identity(), new(HttpStatusCode.Forbidden), Identity(), new(HttpStatusCode.TooManyRequests));
        var client = new DataverseClient(http.Client);
        var invalid = await client.AuditDetailAsync(Scope, "token", Row, Ct);
        Assert.True(invalid.Partial);
        Assert.Equal(new AuditValue("unknown", null), Assert.Single(invalid.Changes).NewValue);
        var shared = await client.AuditDetailAsync(Scope, "token", Row, Ct);
        Assert.Equal("ShareAuditDetail", shared.Kind);
        Assert.Empty(shared.Changes);
        await Fails("forbidden", client.AuditDetailAsync(Scope, "token", Row, Ct));
        await Fails("throttled", client.AuditDetailAsync(Scope, "token", Row, Ct));
    }

    [Fact]
    public async Task RelationshipLinksRequireTheTargetTypeAndMatchingPrimaryKey()
    {
        using var http = new Script(Identity(), Json(new
        {
            AuditDetail = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#Microsoft.Dynamics.CRM.RelationshipAuditDetail",
                ["RelationshipName"] = "accountleads_association",
                ["TargetRecords"] = new[]
                {
                    new Dictionary<string, object> { ["@odata.type"] = "#Microsoft.Dynamics.CRM.lead", ["leadid"] = Record },
                    new Dictionary<string, object> { ["@odata.type"] = "#Microsoft.Dynamics.CRM.contact", ["unknownid"] = Actor }
                }
            }
        }));
        var detail = await new DataverseClient(http.Client).AuditDetailAsync(Scope, "token", Row, Ct);
        Assert.Equal(new AuditLink("accountleads_association", "lead", Record), Assert.Single(detail.Links));
        Assert.Equal("RelationshipAuditDetail", detail.Kind);
        Assert.True(detail.Partial);
        Assert.Empty(detail.Changes);
    }

    [Fact]
    public async Task MalformedDetailsAndOverBudgetReadsFailClosedWithoutReflectingValues()
    {
        using var http = new Script(Identity(), Json(new
        {
            AuditDetail = new Dictionary<string, object?>
            {
                ["@odata.type"] = "#Microsoft.Dynamics.CRM.AttributeAuditDetail",
                ["OldValue"] = new { ownerid = "sensitive", _ownerid_value = Actor }
            }
        }), Identity(), Json(new { text = new string('x', ApiRead.TextBudget) }));
        var client = new DataverseClient(http.Client);
        var conflict = await Assert.ThrowsAsync<DataverseException>(() => client.AuditDetailAsync(Scope, "token", Row, Ct));
        Assert.Equal("invalid_response", conflict.Message);
        await Fails("response_limit", client.AuditDetailAsync(Scope, "token", Row, Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.AuditPageAsync(Scope, "token", Query, null, new CancellationToken(true)));
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task MetadataBindsCurrentReadsAndFinderToSupportedFieldsAndCaller()
    {
        using var http = new Script(Identity(), Metadata(), Identity(), Json(new { value = new[] { new { name = "O'Neil", accountid = Record } } }),
            Identity(), Json(new { accountid = Record, _ownerid_value = Actor, name = "permitted", emailaddress1 = "not requested" }),
            Identity(), Json(new { accountid = Guid.NewGuid() }), Identity(), new(HttpStatusCode.NotFound));
        var client = new DataverseClient(http.Client);
        var table = await client.AuditMetadataAsync(Scope, "token", "account", Ct);
        Assert.StartsWith(Api + "EntityDefinitions(LogicalName='account')?$select=", http.Requests[1].Uri);
        Assert.Contains("IsAuditEnabled", http.Requests[1].Uri);
        Assert.Contains("IsSecured", http.Requests[1].Uri);
        Assert.True(table.AuditingEnabled);
        Assert.True(table.Fields.Single(x => x.Field == "emailaddress1").Secured);
        Assert.False(table.Fields.Single(x => x.Field == "ownerid").AuditingEnabled);
        var matches = await client.FindAuditRecordsAsync(Scope, "token", table, "O'Neil &", Ct);
        Assert.Equal(new AuditRecord(Record, "O'Neil"), Assert.Single(matches));
        Assert.Contains("startswith(name,'O''Neil &')", Uri.UnescapeDataString(http.Requests[3].Uri));
        Assert.Contains("%26", http.Requests[3].Uri);
        Assert.Contains("$top=25", http.Requests[3].Uri);
        var current = await client.AuditCurrentAsync(Scope, "token", table, Record, ["name", "ownerid"], Ct);
        Assert.Equal(2, current.Count);
        Assert.Equal("lookup", current["ownerid"].Kind);
        Assert.Equal("permitted", current["name"].Value);
        Assert.StartsWith(Api + $"accounts({Record:D})?$select=", http.Requests[5].Uri);
        Assert.Contains("_ownerid_value", http.Requests[5].Uri);
        Assert.DoesNotContain("emailaddress1", http.Requests[5].Uri);
        await Fails("invalid_query", client.AuditCurrentAsync(Scope, "token", table, Record, ["notreadable"], Ct));
        await Fails("invalid_query", client.AuditCurrentAsync(Scope, "token", table, Record, ["*"], Ct));
        await Fails("invalid_query", client.AuditCurrentAsync(Scope, "token", table with { EntitySet = "users" }, Record, ["name"], Ct));
        await Fails("invalid_query", client.FindAuditRecordsAsync(Scope with { UserId = Guid.NewGuid() }, "token", table, "other", Ct));
        Assert.Equal(6, http.Requests.Count);
        await Fails("invalid_response", client.AuditCurrentAsync(Scope, "token", table, Record, ["name"], Ct));
        await Fails("not_found", client.AuditCurrentAsync(Scope, "token", table, Record, ["name"], Ct));
    }

    private static HttpResponseMessage Metadata() => Json(new
    {
        LogicalName = "account", EntitySetName = "accounts", PrimaryIdAttribute = "accountid",
        PrimaryNameAttribute = "name", IsAuditEnabled = new { Value = true },
        Attributes = new[]
        {
            new { LogicalName = "accountid", AttributeType = "Uniqueidentifier", IsSecured = false, IsAuditEnabled = new { Value = true }, IsValidForRead = true },
            new { LogicalName = "name", AttributeType = "String", IsSecured = false, IsAuditEnabled = new { Value = true }, IsValidForRead = true },
            new { LogicalName = "ownerid", AttributeType = "Owner", IsSecured = false, IsAuditEnabled = new { Value = false }, IsValidForRead = true },
            new { LogicalName = "emailaddress1", AttributeType = "String", IsSecured = true, IsAuditEnabled = new { Value = true }, IsValidForRead = true },
            new { LogicalName = "notreadable", AttributeType = "String", IsSecured = true, IsAuditEnabled = new { Value = true }, IsValidForRead = false }
        }
    });

    private static HttpResponseMessage Identity(Guid? user = null, Guid? org = null) =>
        Json(new { UserId = user ?? User, OrganizationId = org ?? Org });
    private static HttpResponseMessage Page(string? next = null, Guid? record = null) => Json(new Dictionary<string, object?>
    {
        ["value"] = new[] { new { auditid = Row.AuditId, createdon = Start, objecttypecode = "account",
            _objectid_value = record ?? Record, _userid_value = Actor, operation = 2, action = 2, transactionid = Query.TransactionId } },
        ["@odata.nextLink"] = next
    });
    private static HttpResponseMessage Json(object data) => new(HttpStatusCode.OK)
        { Content = JsonContent.Create(data, options: new JsonSerializerOptions()) };
    private static async Task Fails(string code, Task result) =>
        Assert.Equal(code, (await Assert.ThrowsAsync<DataverseException>(() => result)).Code);

    private sealed class Script(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        public HttpClient Client => field ??= new HttpClient(this, false);
        public List<(string Uri, string? Prefer)> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer token", request.Headers.Authorization?.ToString());
            Requests.Add((request.RequestUri!.OriginalString, request.Headers.TryGetValues("Prefer", out var values) ? values.Single() : null));
            return Task.FromResult(responses[Requests.Count - 1]);
        }
    }
}
