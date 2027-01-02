using System.Net.Http.Headers;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.Validators;
using Studio.Dataverse;

namespace Studio.Web;

internal sealed record AuditOperator(Identity Human, DateTimeOffset Expires);

internal interface IAuditIdentity
{
    Task<AuditOperator> AuthenticateAsync(string token, Guid tenant, CancellationToken ct);
    Task<string> DelegateAsync(DataverseEnvironment target, string token, CancellationToken ct);
}

internal sealed class AuditBearer : IAuditIdentity, IDisposable
{
    private readonly Registration api;
    private readonly Guid desktop;
    // Unverified claims and request parameters never select a discovery server.
    private readonly ConfigurationManager<OpenIdConnectConfiguration> metadata = new(
        "https://login.microsoftonline.com/organizations/v2.0/.well-known/openid-configuration",
        new OpenIdConnectConfigurationRetriever());

    public AuditBearer(IConfiguration config, StudioSettings settings)
    {
        var registration = StudioSettings.LoadClient(config, "Audit", "");
        if (!settings.Configured || registration == null ||
            !Guid.TryParse(config["Studio:Audit:DesktopClientId"], out desktop) || desktop == Guid.Empty ||
            new[] { settings.Owner!.ClientId, settings.Connector!.ClientId, registration.ClientId, desktop }.Distinct().Count() != 4 ||
            registration.Certificate.Thumbprint == settings.Owner.Certificate.Thumbprint ||
            registration.Certificate.Thumbprint == settings.Connector.Certificate.Thumbprint)
            throw new InvalidOperationException("Configure distinct Studio web, Audit API and desktop registrations.");
        api = registration;
    }

    public void Dispose() => api.Certificate.Dispose();

    public static string Token(HttpContext context)
    {
        var header = context.Request.Headers.Authorization;
        if (header.Count != 1 || !AuthenticationHeaderValue.TryParse(header, out var value) ||
            !value.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) ||
            value.Parameter is not { Length: > 0 and <= 16384 } token) throw StudioError.SignIn();
        return token;
    }

    public async Task<AuditOperator> AuthenticateAsync(string token, Guid tenant, CancellationToken ct)
    {
        var configuration = await metadata.GetConfigurationAsync(ct);
        try { return await ValidateAsync(token, tenant, api.ClientId, desktop, configuration); }
        catch (StudioError) { metadata.RequestRefresh(); throw; }
    }

    internal static async Task<AuditOperator> ValidateAsync(string token, Guid tenant, Guid audience, Guid desktopId,
        OpenIdConnectConfiguration metadata)
    {
        if (tenant == Guid.Empty || tenant == StudioAuth.Personal) throw StudioError.SignIn();
        var options = new TokenValidationParameters
        {
            ValidateIssuer = true, ValidIssuer = $"https://login.microsoftonline.com/{tenant:D}/v2.0",
            ValidateAudience = true, ValidAudience = audience.ToString("D"), IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.Zero,
            RequireSignedTokens = true, ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata)
        };
        options.EnableAadSigningKeyIssuerValidation();
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(token, options);
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt) throw StudioError.SignIn();
        string? Claim(string key)
        {
            var claims = result.ClaimsIdentity.FindAll(key).ToArray();
            return claims.Length == 1 ? claims[0].Value : null;
        }
        if (Claim("ver") != "2.0" || Claim("idtyp") is not (null or "user") || string.IsNullOrWhiteSpace(Claim("sub")) ||
            !Guid.TryParse(Claim("tid"), out var tid) || tid != tenant ||
            !Guid.TryParse(Claim("oid"), out var oid) || oid == Guid.Empty ||
            !Guid.TryParse(Claim("azp"), out var client) || client != desktopId ||
            Claim("scp")?.Split(' ').Contains("Audit.Access", StringComparer.Ordinal) != true)
            throw StudioError.SignIn();
        return new(new(tenant, oid, oid.ToString("D")), jwt.ValidTo);
    }

    public async Task<string> DelegateAsync(DataverseEnvironment target, string token, CancellationToken ct)
    {
        var authority = $"https://login.microsoftonline.com/{target.TenantId:D}";
        var application = ConfidentialClientApplicationBuilder.Create(api.ClientId.ToString("D"))
            .WithCertificate(api.Certificate).WithAuthority(authority).Build();
        var result = await application.AcquireTokenOnBehalfOf([StudioAuth.Scope(target.ResourceOrigin)],
            new UserAssertion(token)).ExecuteAsync(ct);
        if (!Guid.TryParse(result.TenantId, out var tenant) || tenant != target.TenantId)
            throw StudioError.SignIn();
        return result.AccessToken;
    }
}
