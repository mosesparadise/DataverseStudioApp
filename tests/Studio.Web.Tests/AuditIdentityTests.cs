using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Studio.Web.Tests;

public sealed class AuditIdentityTests(BoundaryServer server) : IClassFixture<BoundaryServer>
{
    [Fact]
    public async Task Audit_is_opt_in_and_existing_browser_cookies_never_enable_managed_access()
    {
        using var browser = server.Browser(Guid.NewGuid().ToString());
        foreach (var route in new[] { "audit/admin", "managed/audit/policy", "managed/audit/search", "managed/audit/cases" })
        {
            using var response = await browser.PostAsJsonAsync("/api/v1/" + route, new { });
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task AT47_only_the_target_tenant_human_desktop_scope_and_dedicated_api_audience_are_accepted()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "synthetic" };
        var metadata = new OpenIdConnectConfiguration();
        metadata.SigningKeys.Add(key);
        var tenant = Guid.NewGuid();
        var person = Guid.NewGuid();
        var desktop = Guid.NewGuid();
        var audience = Guid.NewGuid();
        string Token(Guid? tid = null, Guid? aud = null, Guid? azp = null, Guid? oid = null,
            string scope = "Audit.Access", string? issuer = null, string type = "user", bool expired = false) =>
            new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer ?? $"https://login.microsoftonline.com/{tid ?? tenant:D}/v2.0",
                Audience = (aud ?? audience).ToString("D"),
                SigningCredentials = new(key, SecurityAlgorithms.RsaSha256),
                NotBefore = DateTime.UtcNow.AddHours(-1),
                Expires = DateTime.UtcNow.AddMinutes(expired ? -2 : 5),
                Claims = new Dictionary<string, object>
                {
                    ["tid"] = (tid ?? tenant).ToString("D"), ["oid"] = (oid ?? person).ToString("D"),
                    ["azp"] = (azp ?? desktop).ToString("D"), ["sub"] = "guest", ["ver"] = "2.0",
                    ["scp"] = scope, ["idtyp"] = type
                }
            });
        var identity = await AuditBearer.ValidateAsync(Token(), tenant, audience, desktop, metadata);
        Assert.Equal(tenant, identity.Human.TenantId);
        Assert.Equal(person, identity.Human.ObjectId);
        foreach (var bad in new[]
                 {
                     Token(tid: Guid.NewGuid()), Token(aud: desktop), Token(azp: Guid.NewGuid()),
                     Token(oid: Guid.Empty), Token(scope: "Other"), Token(issuer: "https://invalid.example/"),
                     Token(type: "app"), Token(expired: true), "malformed"
                 })
        {
            var error = await Assert.ThrowsAsync<StudioError>(() =>
                AuditBearer.ValidateAsync(bad, tenant, audience, desktop, metadata));
            Assert.Equal(401, error.Status);
            Assert.DoesNotContain(bad, error.Message);
        }
    }
}
