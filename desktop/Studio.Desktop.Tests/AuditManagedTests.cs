using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Studio.Dataverse;
using Studio.Identity;
using Xunit;

namespace Studio.Desktop.Tests;

public sealed class AuditManagedTests
{
    private static readonly Guid Tenant = Guid.NewGuid(), Org = Guid.NewGuid(), User = Guid.NewGuid();
    private static readonly DataverseEnvironment Target = new(Tenant,Org,null,"sample",
        new("https://sample.crm.dynamics.com"),new("https://sample.api.crm.dynamics.com"));
    private static readonly ManagedRoute Route = new(new("https://policy.example.org"),Guid.NewGuid(),Guid.NewGuid(),null,null);
    private static readonly DateTimeOffset Start = DateTimeOffset.UtcNow.AddHours(-5);
    private static readonly object Query = new { from = Start.UtcDateTime,to = Start.UtcDateTime.AddHours(2) };
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = Start;
        public override DateTimeOffset GetUtcNow() => Now;
    }
    private sealed class Service : HttpMessageHandler
    {
        public int Revision = 1;
        public bool Changed,Offline;
        public int Grace;
        public int Searches;
        public int Details;
        public string Reveal = "masked";
        public Guid Caller = User;
        public bool ServiceOnly = true;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal(Route.Origin.Host,request.RequestUri!.Host);
            Assert.Equal("Bearer managed-test",request.Headers.Authorization?.ToString());
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Assert.Equal(1,body.GetProperty("protocol").GetInt32());
            Assert.Equal(Tenant,body.GetProperty("tenantId").GetGuid());
            Assert.Equal(Org,body.GetProperty("organizationId").GetGuid());
            if (Offline) throw new HttpRequestException();
            if (request.RequestUri.AbsolutePath.EndsWith("/policy"))
                return new(HttpStatusCode.OK) {Content = JsonContent.Create(new {
                    userId = Caller,organizationId = Org, revision = Revision,serviceOnly = ServiceOnly,graceMinutes = Grace,
                    maxPages = 2,maxDays = 1,pageSize = 50,fields = Array.Empty<object>(),microsoftReveal = Reveal,
                    applicationReveal = "masked",snapshotDays = 7,noteDays = 10,traceLookup = "off"
                })};
            if (request.RequestUri.AbsolutePath.EndsWith("/metadata"))
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new AuditTable("account","accounts","accountid",
                    "name",true,[new AuditField("name","String",false,true,true)])) };
            if (request.RequestUri.AbsolutePath.EndsWith("/detail"))
            {
                Details++;
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new AuditDetail("AttributeAuditDetail",
                    [new AuditChange("name",null,new AuditValue("masked",null))])) };
            }
            Assert.EndsWith("/search",request.RequestUri.AbsolutePath);
            Assert.Equal(Revision,body.GetProperty("revision").GetInt32());
            Searches++;
            if (Changed) Revision++;
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(new {
                rows = new[] {new AuditEvent(Guid.NewGuid(),Start,"account",Guid.NewGuid(),User,null,2,2,Guid.NewGuid())}
            })};
        }
    }

    private sealed class Investigation : IDisposable
    {
        private readonly DesktopWorkspace tab = new(new LiveAccess(new(Target,User,"unknown"),"direct-test",
            "alias",DateTimeOffset.UtcNow.AddMinutes(10),false),"Metadata");
        private readonly HttpClient client;
        public readonly Service Api = new();
        public readonly Clock Time = new();
        public ManagedRoute? Enrollment = Route;
        private readonly AuditWorkspace audit;
        public Investigation()
        {
            client = new(Api);
            audit = new(tab,new(client),client,0,null)
            {
                Clock = Time,
                Confirm = (_,_,_) => throw new InvalidOperationException("Service-only events must not prompt."),
                Enrollment = _ => Enrollment,
                Authenticate = (_,_,_,_,_) => Task.FromResult(new ManagedGrant(User,"managed-test",Time.Now.AddHours(1)))
            };
        }
        public async Task<JsonElement> Call(string op, object? body = null)
        {
            var reply = await audit.ExecuteAsync(op,JsonSerializer.SerializeToElement(body ?? new { query = Query }),default);
            var result = JsonSerializer.SerializeToElement(reply,JsonSerializerOptions.Web);
            Assert.DoesNotContain("managed-test",result.GetRawText());
            return result;
        }
        public void Dispose() { tab.Dispose(); client.Dispose(); }
    }

    [Fact]
    public async Task RevealAllCannotExposeServiceOnlyValuesEvenWithSessionPolicy()
    {
        using var test = new Investigation();
        test.Api.Reveal = "session";
        await test.Call("state");
        var state = await test.Call("start");
        var request = new { searchId = state.GetProperty("searchId").GetGuid(),
            eventId = state.GetProperty("events")[0].GetProperty("id").GetGuid() };
        var read = await test.Call("inspect",request);
        Assert.False(read.GetProperty("detail").GetProperty("changes")[0].GetProperty("canReveal").GetBoolean());
        await Assert.ThrowsAsync<DesktopError>(() => test.Call("revealAll",request));
        Assert.Equal(1,test.Api.Details);
    }

    [Fact]
    public async Task Policy_change_discards_completed_results_and_enrollment_removal_never_falls_back()
    {
        using var test = new Investigation();
        await test.Call("state");
        test.Api.Changed = true;
        var result = await test.Call("start");
        Assert.Empty(result.GetProperty("events").EnumerateArray());
        Assert.Equal(0,result.GetProperty("checked").GetInt32());
        test.Enrollment = null;
        await Assert.ThrowsAsync<DesktopError>(() => test.Call("start"));
        Assert.Equal(1,test.Api.Searches);
    }

    [Fact]
    public async Task Grace_caps_existing_summaries_and_does_not_advance_on_failed_checks()
    {
        using var test = new Investigation();
        test.Api.Grace = 5;
        await test.Call("state");
        await test.Call("start");
        test.Api.Offline = true;
        test.Time.Now = Start.AddMinutes(4);
        var paused = await test.Call("start");
        Assert.True(paused.GetProperty("paused").GetBoolean());
        Assert.Equal(Start.AddMinutes(5),paused.GetProperty("graceUntil").GetDateTimeOffset());
        Assert.Single(paused.GetProperty("events").EnumerateArray());
        Assert.DoesNotContain("recordId",paused.GetRawText());
        Assert.Equal(1,test.Api.Searches);
        test.Time.Now = Start.AddMinutes(5);
        await Assert.ThrowsAsync<HttpRequestException>(() => test.Call("heartbeat"));
        test.Api.Offline = false;
        Assert.Empty((await test.Call("state")).GetProperty("events").EnumerateArray());
    }

    [Fact]
    public async Task Reject_another_delegated_caller_or_direct_route_for_assigned_identity()
    {
        using var test = new Investigation();
        test.Api.Caller = Guid.NewGuid();
        await Assert.ThrowsAsync<DesktopError>(() => test.Call("state"));
        using var assigned = new Investigation { Enrollment = Route with { Assigned = Guid.NewGuid() } };
        assigned.Api.ServiceOnly = false;
        await Assert.ThrowsAsync<DesktopError>(() => assigned.Call("state"));
    }
}
