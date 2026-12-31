using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Studio.Correlation;
using Xunit;

namespace Studio.Dataverse.Tests;

public class DataverseClientTests
{
    private const string Api = "https://nimbus.api.crm4.dynamics.com";
    private const string Resource = "https://nimbus.crm4.dynamics.com";
    private const string Traces = Api + "/api/data/v9.2/plugintracelogs";
    private static readonly Guid Tenant = Guid.NewGuid(), Org = Guid.NewGuid(), User = Guid.NewGuid();
    private static readonly Guid Anchor = Guid.NewGuid(), Correlation = Guid.NewGuid();
    private static readonly DataverseEnvironment Environment = new(Tenant, Org, "env", "UAT", new(Resource), new(Api));
    private static readonly VerifiedEnvironment Scope = new(Environment, User, "unknown");
    private static readonly TraceQuery ByRequest = new(RequestId: Guid.NewGuid());
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task DiscoveryFiltersDisabledForeignAndUnsafeTargetsBeforeVerification()
    {
        object Instance(Guid tenant, string url = Resource, string api = Api, int state = 0) =>
            new { TenantId = tenant, Id = Org, Url = url, ApiUrl = api, State = state, FriendlyName = "UAT", EnvironmentId = "env" };
        using var http = new Script(
            Json(new
            {
                value = new[] {
                Instance(Guid.NewGuid()), Instance(Tenant, state: 1), Instance(Tenant, api: "https://foreign.api.crm4.dynamics.com"),
                Instance(Tenant, url: "http://nimbus.crm4.dynamics.com"), Instance(Tenant)
            }
            }),
            Json(new { OrganizationId = Org, UserId = User }), Json(new { value = Array.Empty<object>() }),
            Json(new { plugintracelogsetting = 1 }));
        var client = new DataverseClient(http.Client);
        var found = Assert.Single(await client.DiscoverAsync(Tenant, "discovery", Ct));
        Assert.Equal(Environment, found);
        var verified = await client.VerifyAsync(found, "organization", true, Ct);
        Assert.Equal(Scope with { Capture = "exceptions" }, verified);
        Assert.StartsWith("https://globaldisco.crm.dynamics.com/api/discovery/v2.0/Instances?", http.Requests[0].Url);
        Assert.Equal("Bearer discovery", http.Requests[0].Auth);
        Assert.All(http.Requests.Skip(1), r => Assert.Equal("Bearer organization", r.Auth));
        Assert.EndsWith("/api/data/v9.2/WhoAmI", http.Requests[1].Url);
        Assert.EndsWith("plugintracelogs?$select=plugintracelogid,organizationid&$top=1", http.Requests[2].Url);
        Assert.EndsWith($"organizations({Org})?$select=plugintracelogsetting", http.Requests[3].Url);
        Assert.Null(http.Client.DefaultRequestHeaders.Authorization);
    }

    [Theory]
    [InlineData(Api + "/other/..")]
    [InlineData(Api + "?q")]
    [InlineData(Api + "#")]
    [InlineData(Api + ":8080")]
    [InlineData(Api + ".invalid")]
    [InlineData("https://u@nimbus.api.crm4.dynamics.com")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://nimbus.api.crm9.dynamics.com")]
    public async Task InvalidOriginNeverReceivesToken(string url)
    {
        using var http = new Script();
        var env = Environment with { ApiOrigin = new Uri(url) };
        await Fails("invalid_environment", new DataverseClient(http.Client).VerifyAsync(env, "secret", false, Ct));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task RevalidationRejectsIdentityChangesAndMissingReadAccess()
    {
        using var http = new Script(Json(new { OrganizationId = Org, UserId = Guid.NewGuid() }),
            Json(new { OrganizationId = Guid.NewGuid(), UserId = User }),
            Json(new { OrganizationId = Org, UserId = User }), new(HttpStatusCode.Forbidden));
        var client = new DataverseClient(http.Client);
        await Fails("user_mismatch", client.RevalidateAsync(Scope, "token", Ct));
        await Fails("organization_mismatch", client.VerifyAsync(Environment, "token", false, Ct));
        await Fails("forbidden", client.VerifyAsync(Environment, "token", false, Ct));
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task SearchUsesUtcHalfOpenWindowTypedPredicatesAndOnlyMetadata()
    {
        var start = DateTimeOffset.Parse("2026-05-12T11:30:00+02:00");
        var filter = new TraceQuery(start, start.AddMinutes(15), TypeName: "A'B%+&", Message: "Update", Entity: "account",
            Mode: 1, MinDepth: 3, MaxDepth: 5, MinDurationMs: 25, StepId: Guid.NewGuid());
        var row = new
        {
            plugintracelogid = Anchor,
            organizationid = Org,
            correlationid = Correlation,
            requestid = Guid.Empty,
            createdon = start,
            depth = 3,
            mode = 7,
            operationtype = 11,
            performanceexecutionduration = -1
        };
        using var http = new Script(Json(new { value = new object[] { row, new { plugintracelogid = "bad" } } }));
        var result = await new DataverseClient(http.Client).SearchAsync(Scope, "token", filter, Ct);
        var saved = Assert.Single(result.Rows);
        Assert.Equal(Anchor, saved.Id);
        Assert.Equal(Correlation, saved.CorrelationId);
        Assert.Null(saved.RequestId);
        Assert.Equal(7, saved.Mode);
        Assert.Equal(11, saved.OperationType);
        Assert.Equal(TimeSpan.Zero, saved.CreatedAt!.Value.Offset);
        Assert.Null(saved.StartedAt);
        Assert.Null(saved.DurationMs);
        Assert.Null(saved.HasException);
        Assert.NotEmpty(result.Warnings);
        var seen = Assert.Single(http.Requests);
        Assert.Equal("odata.maxpagesize=100", seen.Prefer);
        var url = Uri.UnescapeDataString(seen.Url);
        Assert.Contains("createdon ge 2026-05-12T09:30:00", url);
        Assert.Contains("createdon lt 2026-05-12T09:45:00", url);
        Assert.Contains("typename eq 'A''B%+&'", url);
        Assert.Contains("messagename eq 'Update'", url);
        Assert.Contains("primaryentity eq 'account'", url);
        Assert.Contains($"pluginstepid eq {filter.StepId}", url);
        Assert.Contains("depth ge 3", url);
        Assert.Contains("depth le 5", url);
        Assert.Contains("mode eq 1", url);
        Assert.Contains("performanceexecutionduration ge 25", url);
        Assert.EndsWith("$orderby=createdon desc,plugintracelogid asc", url);
        foreach (var disallowed in new[] { "constructor", "configuration", "profile", "exceptiondetails", "messageblock" })
            Assert.DoesNotContain(disallowed, url);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    [InlineData(30)]
    [InlineData(366)]
    public async Task ExtendedSearchUsesExactUtcBoundariesWithoutSplittingTheWindow(int days)
    {
        var from = DateTimeOffset.Parse("2024-01-01T05:30:00+05:30");
        var to = from.AddDays(days).ToOffset(TimeSpan.FromHours(-5));
        using var http = new Script(Page([]));
        var result = await new DataverseClient(http.Client).SearchAsync(Scope, "token", new(from, to), Ct);
        Assert.False(result.Limited);
        var request = Assert.Single(http.Requests);
        var url = Uri.UnescapeDataString(request.Url);
        Assert.Contains($"$filter=createdon ge {from.UtcDateTime:O} and createdon lt {to.UtcDateTime:O}&", url);
        Assert.DoesNotContain("messageblock", url);
        Assert.DoesNotContain("exceptiondetails", url);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task CustomSearchStopsAfterTenPagesAndReportsPartialResults(int pageSize)
    {
        var from = DateTimeOffset.Parse("2026-05-12T11:30:00+02:00");
        var pages = Enumerable.Range(1, 10).Select(page =>
            Page(Enumerable.Range(0, pageSize).Select(_ => Row(Guid.NewGuid())).ToArray(),
                Traces + "?$skiptoken=" + page)).ToArray();
        using var http = new Script(pages);
        var result = await new DataverseClient(http.Client).SearchAsync(Scope, "token",
            new(from, from.AddDays(42).AddMinutes(17)), Ct);
        Assert.Equal(10 * pageSize, result.Rows.Count);
        Assert.Equal(10, http.Requests.Count);
        Assert.All(http.Requests, request => Assert.Equal("odata.maxpagesize=100", request.Prefer));
        Assert.True(result.Limited);
        Assert.Contains(result.Warnings, warning => warning.Contains("partial"));
    }

    [Fact]
    public async Task InvalidQueryOrDetailDoesNotContactDataverse()
    {
        var now = DateTimeOffset.UtcNow;
        using var http = new Script();
        var client = new DataverseClient(http.Client);
        TraceQuery[] invalid = [
            new(), new(From: now), new(To: now), new(now, now), new(now, now.AddMinutes(-1)),
            new(now, now.AddDays(366).AddTicks(1)), new(now, now.AddMinutes(1), Mode: 2),
            new(now, now.AddMinutes(1), MinDepth: 4, MaxDepth: 3), new(RequestId: Guid.Empty),
            ByRequest with { Message = "Update" }, ByRequest with { From = now }
        ];
        foreach (var query in invalid)
            await Fails("invalid_query", client.SearchAsync(Scope, "token", query, Ct));
        await Fails("invalid_field", client.DetailAsync(Scope, "token", Anchor, Correlation, "configuration", Ct));
        await Fails("invalid_query", client.OpenAsync(Scope, "token", null, null, Ct));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task CorrelationExpansionPinsAnchorOnceAcrossOpaqueContinuation()
    {
        var second = Guid.NewGuid();
        var continuation = Traces + "?$skiptoken=%253cfoo%2520x%253d%27A%2b%27%253e";
        using var http = new Script(Json(Row(Anchor)), Page([Row(second)], continuation), Page([Row(Anchor)]));
        var result = await new DataverseClient(http.Client).OpenAsync(Scope, "token", Correlation, Anchor, Ct);
        Assert.False(result.Limited);
        Assert.Equal(new[] { Anchor, second }, result.Rows.Select(r => r.Id));
        Assert.StartsWith($"{Traces}({Anchor})?$select=", http.Requests[0].Url);
        var expansion = Uri.UnescapeDataString(http.Requests[1].Url);
        Assert.Contains("performanceconstructorstarttime", expansion);
        Assert.Contains($"$filter=correlationid eq {Correlation}&$orderby=createdon asc,plugintracelogid asc", expansion);
        Assert.Equal(continuation, http.Requests[2].Url);
        Assert.All(http.Requests.Skip(1), r => Assert.Equal("odata.maxpagesize=250", r.Prefer));
    }

    [Fact]
    public async Task OpenSingletonAndRequestIdLookupIgnoreDates()
    {
        using var http = new Script(Json(new { plugintracelogid = Anchor, organizationid = Org }), Page([]));
        var client = new DataverseClient(http.Client);
        var row = Assert.Single((await client.OpenAsync(Scope, "token", null, Anchor, Ct)).Rows);
        Assert.Null(row.CorrelationId);
        await client.SearchAsync(Scope, "token", ByRequest, Ct);
        Assert.Contains($"$filter=requestid eq {ByRequest.RequestId}&", Uri.UnescapeDataString(http.Requests[1].Url));
    }

    [Theory]
    [InlineData("https://foreign.api.crm4.dynamics.com/api/data/v9.2/plugintracelogs?$skiptoken=1")]
    [InlineData(Traces + "(123)?$skiptoken=1")]
    [InlineData(Traces + "?$skiptoken=1#redirect")]
    [InlineData(Traces + "?%24select=configuration&$skiptoken=1")]
    [InlineData(Traces + "?$expand=contact&$skiptoken=1")]
    [InlineData(Api + "/api/data/v9.2/contacts?$skiptoken=1")]
    public async Task UnsafePageLinkStopsBeforeAnotherRequest(string link)
    {
        using var http = new Script(Page([], link));
        await Fails("invalid_continuation", new DataverseClient(http.Client).SearchAsync(Scope, "token", ByRequest, Ct));
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task RejectsForeignRowsAndChangedCorrelationBeforeReturningContent()
    {
        using var http = new Script(Page([Row(Anchor), new { organizationid = Guid.NewGuid() }]),
            Json(Row(Anchor)), Json(new { plugintracelogid = Anchor, organizationid = Org, correlationid = Guid.NewGuid(), messageblock = "private" }));
        var client = new DataverseClient(http.Client);
        await Fails("organization_mismatch", client.OpenAsync(Scope, "token", Correlation, null, Ct));
        await Fails("trace_mismatch", client.OpenAsync(Scope, "token", Guid.NewGuid(), Anchor, Ct));
        await Fails("trace_mismatch", client.DetailAsync(Scope, "token", Anchor, Correlation, "messageblock", Ct));
    }

    [Fact]
    public async Task ClassificationChecksOnlyKnownRowsAndDoesNotReturnRawValues()
    {
        var ids = Enumerable.Range(0, 26).Select(_ => Guid.NewGuid()).ToArray();
        var rows = ids.Select(id => new TraceRow(id, Correlation, null, null, null, null, null, null, null, null, null, null, null)).ToArray();
        object Detail(Guid id, string? text) => new { organizationid = Org, plugintracelogid = id, correlationid = Correlation, exceptiondetails = text };
        using var http = new Script(Page([Detail(ids[0], "private"), Detail(ids[1], "  ")]), Page([Detail(ids[25], "err")]));
        var result = await new DataverseClient(http.Client).ClassifyAsync(Scope, "token", rows, Ct);
        Assert.True(result[0].HasException);
        Assert.False(result[1].HasException);
        Assert.Null(result[2].HasException);
        Assert.True(result[25].HasException);
        Assert.DoesNotContain("private", result[0].ToString());
        Assert.DoesNotContain(ids[25].ToString(), http.Requests[0].Url);
        Assert.Contains(ids[25].ToString(), http.Requests[1].Url);
        Assert.DoesNotContain("messageblock", http.Requests[0].Url);
    }

    [Fact]
    public async Task ClassificationLeavesRowsAfterTheBudgetUncheckedAndRejectsUnknownRows()
    {
        var rows = Enumerable.Range(1, 201)
            .Select(_ => new TraceRow(Guid.NewGuid(), Correlation, null, null, null, null, null, null, null, null, null, null, null))
            .ToArray();
        var pages = rows.Take(200).Chunk(25).Select(batch => Page(batch.Select(row => new
        {
            organizationid = Org,
            plugintracelogid = row.Id,
            correlationid = Correlation,
            exceptiondetails = "failure"
        }).Cast<object>().ToArray()));
        using var http = new Script([.. pages, Page([Row(Guid.NewGuid())])]);
        var client = new DataverseClient(http.Client);
        var classified = await client.ClassifyAsync(Scope, "token", rows, Ct);
        Assert.Equal(8, http.Requests.Count);
        Assert.All(classified.Take(200), row => Assert.True(row.HasException));
        Assert.Null(classified[200].HasException);
        Assert.All(rows, row => Assert.Null(row.HasException));
        await Fails("trace_mismatch", client.ClassifyAsync(Scope, "token", rows, Ct));
    }

    [Fact]
    public async Task ConcurrencyLimitIsPerUserAndQueuedCancellationReleasesTheSlot()
    {
        var gate = new ReadGate();
        var blocked = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = gate.RunAsync(Scope, () => blocked.Task, Ct);
        var second = gate.RunAsync(Scope, () => blocked.Task, Ct);
        using var cancel = new CancellationTokenSource();
        var third = gate.RunAsync(Scope, () => Task.FromResult(3), cancel.Token);
        Assert.False(third.IsCompleted);
        var other = gate.RunAsync(Scope with { UserId = Guid.NewGuid() }, () => Task.FromResult(4), Ct);
        Assert.Equal(4, await other.WaitAsync(TimeSpan.FromSeconds(1)));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => third);
        blocked.SetResult(1);
        await Task.WhenAll(first, second);
        Assert.Equal(5, await gate.RunAsync(Scope, () => Task.FromResult(5), Ct));
    }

    [Fact]
    public async Task SelectedDetailHasAnExplicitRestrictedOrClippedState()
    {
        object Detail(string? text) => new { organizationid = Org, plugintracelogid = Anchor, correlationid = Correlation, messageblock = text };
        var prefix = new string('x', 128 * 1024 - 2);
        using var http = new Script(Json(Detail(null)), Json(Detail(prefix + "👋")));
        var client = new DataverseClient(http.Client);
        Assert.Equal(new TraceDetail("emptyOrRestricted", null), await client.DetailAsync(Scope, "token", Anchor, Correlation, "messageblock", Ct));
        var clipped = await client.DetailAsync(Scope, "token", Anchor, Correlation, "messageblock", Ct);
        Assert.Equal("clipped", clipped.State);
        Assert.Equal(prefix, clipped.Text);
        Assert.DoesNotContain("exceptiondetails", http.Requests[0].Url);
    }

    [Fact]
    public async Task ThrottleAndDenialAreSanitizedWithoutRetries()
    {
        using var http = new Script(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
        {
            Headers = { RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(60)) },
            Content = new StringContent("secret error body")
        }, new(HttpStatusCode.Unauthorized));
        var client = new DataverseClient(http.Client);
        var failure = await Fails("throttled", client.SearchAsync(Scope, "token", ByRequest, Ct));
        Assert.Equal(429, failure.StatusCode);
        Assert.Equal(60, failure.RetryAfterSeconds);
        Assert.DoesNotContain("secret", failure.ToString());
        var cooldown = await Fails("throttled", client.SearchAsync(Scope, "token", ByRequest, Ct));
        Assert.InRange(cooldown.RetryAfterSeconds!.Value, 1, 60);
        Assert.Single(http.Requests);
        await Fails("unauthorized", client.SearchAsync(Scope with { UserId = Guid.NewGuid() }, "token", ByRequest, Ct));
        Assert.Equal(2, http.Requests.Count);
    }

    [Theory]
    [InlineData("10.1.2.3", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.2.1", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:192.168.0.1", false)]
    [InlineData("fe80::123", false)]
    [InlineData("fd12::1", false)]
    [InlineData("2001:db8::123", false)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("20.0.1.1", true)]
    public void RestrictsDestinationAddresses(string address, bool allowed) =>
        Assert.Equal(allowed, DataverseTransport.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task DisallowsRedirectsAndRepeatedLinks()
    {
        using var handler = DataverseTransport.CreateHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.NotNull(handler.ConnectCallback);
        var link = Traces + "?$skiptoken=two";
        using var http = new Script(new(HttpStatusCode.Redirect), Page([], link), Page([], link));
        var client = new DataverseClient(http.Client);
        await Fails("invalid_response", client.SearchAsync(Scope, "token", ByRequest, Ct));
        await Fails("invalid_continuation", client.SearchAsync(Scope, "token", ByRequest, Ct));
        Assert.Equal(3, http.Requests.Count);
    }

    [Fact]
    public async Task InvalidJsonExcessiveReadsAndCancellationDoNotLeakOrRetry()
    {
        using var http = new Script(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("private") },
            Json(new { value = Array.Empty<object>(), payload = new string('x', 8 * 1024 * 1024) }));
        var client = new DataverseClient(http.Client);
        var bad = await Fails("invalid_response", client.SearchAsync(Scope, "token", ByRequest, Ct));
        Assert.DoesNotContain("private", bad.ToString());
        await Fails("response_limit", client.SearchAsync(Scope, "token", ByRequest, Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.SearchAsync(Scope, "token", ByRequest, new CancellationToken(canceled: true)));
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task BoundedExpansionReservesAnchorAndReportsPartialResults()
    {
        var pages = Enumerable.Range(1, 4).Select(i =>
            Page(Enumerable.Range(0, 250).Select(_ => Row(Guid.NewGuid())).ToArray(),
                i == 4 ? null : Traces + "?$skiptoken=" + i)).ToArray();
        using var http = new Script([Json(Row(Anchor)), .. pages]);
        var result = await new DataverseClient(http.Client).OpenAsync(Scope, "token", Correlation, Anchor, Ct);
        Assert.Equal(1000, result.Rows.Count);
        Assert.Equal(Anchor, result.Rows[0].Id);
        Assert.True(result.Limited);
        Assert.Contains(result.Warnings, message => message.Contains("partial"));
        Assert.Equal(5, http.Requests.Count);
    }

    [Fact]
    public async Task ConflictingRowsAreReadAgainAndUnresolvedObservationsAreOmitted()
    {
        object Observation(int depth) => new { plugintracelogid = Anchor, organizationid = Org, correlationid = Correlation, depth };
        using var http = new Script(Page([Observation(1), Observation(2)]), Json(Observation(2)),
            Page([Observation(1), Observation(2)]), Json(Observation(3)));
        var client = new DataverseClient(http.Client);
        var confirmed = await client.OpenAsync(Scope, "token", Correlation, null, Ct);
        Assert.Equal(2, Assert.Single(confirmed.Rows).Depth);
        var unresolved = await client.OpenAsync(Scope, "token", Correlation, null, Ct);
        Assert.Empty(unresolved.Rows);
        Assert.Contains(unresolved.Warnings, value => value.Contains("conflicting"));
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task RetriesTransientGetAndToleratesDeniedOptionalEnrichment()
    {
        using var http = new Script(new(HttpStatusCode.ServiceUnavailable), Json(new { OrganizationId = Org, UserId = User }),
            Page([]), new(HttpStatusCode.Forbidden));
        var target = await new DataverseClient(http.Client).VerifyAsync(Environment, "token", true, Ct);
        Assert.Equal("unknown", target.Capture);
        Assert.Equal(4, http.Requests.Count);
        Assert.Equal(http.Requests[0], http.Requests[1]);
    }

    private static object Row(Guid id) => new { plugintracelogid = id, organizationid = Org, correlationid = Correlation };
    private static HttpResponseMessage Page(object[] rows, string? next = null) =>
        Json(new Dictionary<string, object?> { ["value"] = rows, ["@odata.nextLink"] = next });
    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: new System.Text.Json.JsonSerializerOptions()) };

    private static async Task<DataverseException> Fails(string code, Task task)
    {
        var error = await Assert.ThrowsAsync<DataverseException>(() => task);
        Assert.Equal(code, error.Code);
        return error;
    }

    private sealed record Call(string Url, string? Auth, string? Prefer);

    private sealed class Script(params HttpResponseMessage[] script) : HttpMessageHandler
    {
        public List<Call> Requests { get; } = new();
        public HttpClient Client => field ??= new HttpClient(this, false);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("4.0", request.Headers.GetValues("OData-Version").Single());
            var prefer = request.Headers.TryGetValues("Prefer", out var values) ? values.Single() : null;
            Requests.Add(new(request.RequestUri!.OriginalString, request.Headers.Authorization?.ToString(), prefer));
            return Task.FromResult(script[Requests.Count - 1]);
        }
    }
}
