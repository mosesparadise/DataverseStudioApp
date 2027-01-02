using System.Text.Json;
using Xunit;

namespace Studio.Desktop.Tests;

public class AuditRequestTests
{
    private static readonly Uri Origin = new("https://sample.crm.dynamics.com");
    private const string From = "2026-01-01T00:00:00Z";
    private const string To = "2026-01-02T00:00:00Z";
    private static SearchSpec Parse(object body) => AuditRequest.Parse(JsonSerializer.SerializeToElement(body),Origin);

    [Fact]
    public void Parse_only_local_model_driven_record_urls()
    {
        var id = Guid.NewGuid();
        string link = $"{Origin}main.aspx?pagetype=entityrecord&etn=account&id=%7B{id:D}%7D";
        var search = Parse(new { url = link,from = From,to = To });
        Assert.Equal("account",search.Query.Table);
        Assert.Equal(id,search.Query.RecordId);
        foreach (var bad in new[] { link.Replace("sample","other"),link.Replace("https","http"),
            link.Replace("main.aspx","open"),link + "&etn=contact",link.Replace("entityrecord","entitylist"),
            link.Replace("sample","someone@sample"),link + "#private" })
            Assert.Throws<DesktopError>(() => Parse(new { url = bad,from = From,to = To }));
    }

    [Fact]
    public void Caps_scope_and_forbids_injected_commands_and_untrusted_continuations()
    {
        Assert.Equal(100,Parse(new {from = From,to = To}).Query.PageSize);
        foreach (var invalid in new object[]
        {
            new { from = From, to = "2026-01-02T00:01:00Z" },
            new { from = From, to = "2026-01-09T00:00:00Z",table = "account" },
            new { from = From, to = To, actorId = Guid.Empty },
            new { from = From, to = To, table = "account", field = "counter or 1" },
            new { from = From, to = To, field = "foo" },
            new { from = From, to = To, cursor = "fake" },
            new { from = From, to = To, pageSize = 800 },
            new { from = From, to = To, value = "value" }
        }) Assert.Throws<DesktopError>(() => Parse(invalid));
        foreach (var invalid in new object[]
        {
            new { op = "start", query = new {from = From,to = To}, token = "malformed" },
            new { op = "export", path = "report.csv" },
            new { op = "next" }, new { op = "inspect",eventId = Guid.NewGuid() },
            new { op = "get", path = "accounts" }
        }) Assert.Throws<DesktopError>(() => AuditRequest.Validate(JsonSerializer.SerializeToElement(invalid)));
    }

    [Theory]
    [InlineData("http://audit.example.org")]
    [InlineData("https://user@audit.example.org")]
    [InlineData("https://audit.example.org/?x=1")]
    [InlineData("https://audit.example.org:8443")]
    [InlineData("https://127.0.0.1")]
    public void Reject_untrusted_managed_routes(string origin)
    {
        var api = Guid.NewGuid().ToString();
        Assert.Throws<DesktopError>(() => ManagedRoute.Parse(key => key == "Origin" ? origin : api));
    }
}
