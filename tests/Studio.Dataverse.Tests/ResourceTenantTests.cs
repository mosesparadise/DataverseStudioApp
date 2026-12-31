using System.Net;
using Xunit;

namespace Studio.Dataverse.Tests;

public sealed class ResourceTenantTests
{
    private const string Tenant = "7eba1444-34b8-401f-b252-d4b74d9ffa51";
    private const string Resource = "https://nimbus.crm4.dynamics.com";
    private const string Authority = "https://login.microsoftonline.com/" + Tenant;
    private const string Valid = "Bearer authorization_uri=" + Authority + "/oauth2/authorize, resource_id=" + Resource + "/";
    private static readonly Uri Origin = new(Resource);

    private sealed class Probe(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public int Count { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Count++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(Resource + "/api/data/v9.2/WhoAmI", request.RequestUri?.AbsoluteUri);
            Assert.Null(request.Headers.Authorization);
            Assert.False(request.Headers.Contains("Cookie"));
            Assert.Null(request.Content);
            return Task.FromResult(respond());
        }
    }

    private static HttpResponseMessage Reply(params string[] values)
    {
        var result = new HttpResponseMessage(HttpStatusCode.Unauthorized);
        if (values.Length > 0) Assert.True(result.Headers.TryAddWithoutValidation("WWW-Authenticate", values));
        return result;
    }

    private static async Task Fails(Func<HttpResponseMessage> respond)
    {
        using var probe = new Probe(respond);
        var ex = await Assert.ThrowsAsync<DataverseException>(
            () => DataverseTransport.DiscoverTenantAsync(Origin, probe, default));
        Assert.Equal("tenant_discovery", ex.Code);
        Assert.Equal("tenant_discovery", ex.Message);
        Assert.Null(ex.InnerException);
        Assert.Equal(1, probe.Count);
    }

    [Theory]
    [InlineData(Valid)]
    [InlineData("Bearer resource_id=\"" + Resource + "\", authorization_uri=\"" + Authority + "\"")]
    [InlineData("BEARER AUTHORIZATION_URI=" + Authority + "/oauth2/v2.0/authorize,RESOURCE_ID=" + Resource + ":443/")]
    [InlineData("bearer authorization_uri=https://login.windows.net/" + Tenant + "/, resource_id=" + Resource)]
    public async Task ReadsOnlyTheTenantIdFromAnAnonymousWebApiChallenge(string challenge)
    {
        using var probe = new Probe(() => Reply(challenge));
        var tenant = await DataverseTransport.DiscoverTenantAsync(new Uri("HTTPS://NIMBUS.CRM4.DYNAMICS.COM:443/"), probe, default);
        Assert.Equal(Guid.Parse(Tenant), tenant);
        Assert.Equal(1, probe.Count);
    }

    [Theory]
    [InlineData("http://nimbus.crm4.dynamics.com")]
    [InlineData("https://nimbus.crm4.dynamics.com/other/..")]
    [InlineData("https://nimbus.crm4.dynamics.com:8443")]
    [InlineData("https://nimbus.crm4.dynamics.com.example.org")]
    [InlineData("https://nimbus.crm9.dynamics.com")]
    public async Task RejectsInvalidOriginsBeforeAnyRequest(string url)
    {
        using var probe = new Probe(() => Reply(Valid));
        var ex = await Assert.ThrowsAsync<DataverseException>(
            () => DataverseTransport.DiscoverTenantAsync(new Uri(url), probe, default));
        Assert.Equal("invalid_environment", ex.Code);
        Assert.Equal(0, probe.Count);
    }

    [Theory]
    [InlineData("https://login.microsoftonline.com/common/oauth2/authorize")]
    [InlineData("https://login.microsoftonline.com/organizations")]
    [InlineData("https://login.microsoftonline.com/00000000-0000-0000-0000-000000000000")]
    [InlineData("https://login.microsoftonline.com.example.org/" + Tenant)]
    [InlineData("https://login.microsoftonline.com:1234/" + Tenant)]
    [InlineData("https://login.microsoftonline.com@other.example/" + Tenant)]
    [InlineData("https://login.microsoftonline.com/other/../" + Tenant)]
    [InlineData("http://login.microsoftonline.com/" + Tenant)]
    [InlineData(Authority + "/oauth2/token")]
    [InlineData(Authority + "?q")]
    [InlineData(Authority + "#fragment")]
    [InlineData(Authority + "\"")]
    public Task RefusesUntrustedOrNonSpecificAuthorities(string authority) =>
        Fails(() => Reply("Bearer authorization_uri=" + authority + ", resource_id=" + Resource));

    [Theory]
    [InlineData("Bearer authorization_uri=" + Authority)]
    [InlineData("Bearer resource_id=" + Resource)]
    [InlineData("Bearer authorization_uri=" + Authority + ", resource_id=https://other.crm4.dynamics.com")]
    [InlineData("Bearer authorization_uri=" + Authority + ", resource_id=" + Resource + "/path/..")]
    [InlineData("BearerX authorization_uri=" + Authority + ", resource_id=" + Resource)]
    [InlineData("Basic realm=anything, " + Valid)]
    [InlineData(Valid + ", AUTHORIZATION_URI=" + Authority)]
    [InlineData(Valid + ", Resource_Id=" + Resource)]
    [InlineData(Valid + ", " + Valid)]
    [InlineData(Valid + ",")]
    public Task RequiresAnUnambiguousChallengeBoundToTheTarget(string challenge) => Fails(() => Reply(challenge));

    [Fact]
    public async Task RejectsMissingDuplicateAndOversizedChallenges()
    {
        await Fails(() => Reply());
        await Fails(() => Reply(Valid, Valid));
        await Fails(() => Reply(Valid + new string(' ', 4096)));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.Forbidden)]
    public Task RejectsNonChallengeResponsesAndNeverFollowsRedirects(HttpStatusCode status) =>
        Fails(() =>
        {
            var response = Reply(Valid);
            response.StatusCode = status;
            response.Headers.Location = new Uri("https://other.example");
            return response;
        });

    [Fact]
    public async Task SuppressesTransportDiagnosticsAndPreservesCancellation()
    {
        await Fails(() => throw new HttpRequestException("sensitive target"));
        await Fails(() => throw new TaskCanceledException("sensitive target"));
        using var probe = new Probe(() => Reply(Valid));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => DataverseTransport.DiscoverTenantAsync(Origin, probe, new CancellationToken(true)));
        Assert.Equal(0, probe.Count);
    }
}
