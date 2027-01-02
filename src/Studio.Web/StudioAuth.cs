using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensibility;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Validators;

namespace Studio.Web;

internal sealed record Registration(Guid ClientId, X509Certificate2 Certificate, string Callback);

internal sealed record StudioSettings(string Origin, Registration? Owner, Registration? Connector)
{
    public bool Configured => Owner != null && Connector != null && Owner.ClientId != Connector.ClientId &&
                              Owner.Certificate.Thumbprint != Connector.Certificate.Thumbprint;

    public static StudioSettings Load(IConfiguration config)
    {
        var origin = new Uri(config["Studio:Origin"]!, UriKind.Absolute);
        if (origin.Scheme != "https" || origin.UserInfo != "" || origin.AbsolutePath != "/" ||
            origin.Fragment != "" || origin.Query != "") throw new InvalidOperationException("Invalid Studio origin.");
        return new(origin.GetLeftPart(UriPartial.Authority), LoadClient(config, "Owner", "/signin-studio"),
            LoadClient(config, "Connector", "/signin-connector"));
    }

    internal static Registration? LoadClient(IConfiguration config, string role, string callback)
    {
        var thumb = config[$"Studio:{role}:Thumbprint"];
        if (!Guid.TryParse(config[$"Studio:{role}:ClientId"], out var id) || id == Guid.Empty ||
            string.IsNullOrEmpty(thumb) || thumb.Length != 40 || !thumb.All(Uri.IsHexDigit)) return null;
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadOnly);
        var certificate = store.Certificates.Find(X509FindType.FindByThumbprint, thumb, false)
            .FirstOrDefault(cert => cert.HasPrivateKey && cert.NotAfter > DateTime.Now && cert.NotBefore <= DateTime.Now);
        return certificate == null ? null : new(id, certificate, callback);
    }
}

internal sealed class Delegation(Identity account, IConfidentialClientApplication app, IAccount msalAccount)
    : IDelegation
{
    public Identity Account => account;

    public async Task<string> AccessAsync(Uri origin, CancellationToken cancellation)
    {
        var result = await app.AcquireTokenSilent([StudioAuth.Scope(origin)], msalAccount)
            .WithTenantId(Account.TenantId.ToString("D")).ExecuteAsync(cancellation);
        if (!Guid.TryParse(result.TenantId, out var tenant) || tenant != Account.TenantId ||
            result.Account?.HomeAccountId.Identifier != msalAccount.HomeAccountId.Identifier)
            throw StudioError.Reconnect();
        return result.AccessToken;
    }
}

internal static class StudioAuth
{
    public static readonly Guid Personal = Guid.Parse("9188040d-6c67-4c5b-b112-36a304b66dad");
    public static readonly Uri Discovery = new("https://globaldisco.crm.dynamics.com");
    public static string Scope(Uri origin) => origin.GetLeftPart(UriPartial.Authority) + "/.default";
    private const string Authority = "https://login.microsoftonline.com/organizations/v2.0";
    private const string Transaction = "studio.tx";
    private sealed record Exchange(SignInFlow Flow, IConfidentialClientApplication App, AuthenticationResult Result);

    public static IResult Challenge(HttpContext context, string ticket, StudioSessions sessions)
    {
        var flow = sessions.Consume(context, ticket);
        context.Items[typeof(SignInFlow)] = flow;
        var properties = new AuthenticationProperties { RedirectUri = "/" };
        properties.Items[Transaction] = flow.Ticket;
        return Results.Challenge(properties, [flow.Scheme]);
    }

    private static StudioSessions Sessions(HttpContext c) => c.RequestServices.GetRequiredService<StudioSessions>();

    public static void AddStudioAuth(this IServiceCollection services, StudioSettings settings)
    {
        var auth = services.AddAuthentication("Temporary").AddCookie("Temporary");
        if (!settings.Configured) return;
        auth.AddOpenIdConnect("Owner", o => Configure(o, settings, settings.Owner!, false))
            .AddOpenIdConnect("Connector", o => Configure(o, settings, settings.Connector!, true));
    }

    internal static void Configure(OpenIdConnectOptions options, StudioSettings settings, Registration client, bool connector,
        IMsalHttpClientFactory? transport = null)
    {
        options.Authority = Authority;
        options.ClientId = client.ClientId.ToString("D");
        options.CallbackPath = client.Callback;
        options.RemoteSignOutPath = PathString.Empty;
        options.SignInScheme = "Temporary";
        options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.ResponseMode = OpenIdConnectResponseMode.FormPost;
        options.UsePkce = true;
        options.SaveTokens = false;
        options.MapInboundClaims = false;
        // Keep the validated issuer claim for the final tenant-local identity check.
        options.ClaimActions.Clear();
        options.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(10);
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        if (connector)
        {
            options.Scope.Add("offline_access");
            options.Scope.Add(Scope(Discovery));
        }
        var validation = options.TokenValidationParameters;
        validation.ValidateIssuer = validation.ValidateAudience = validation.ValidateLifetime = true;
        validation.ValidAudience = options.ClientId;
        validation.IssuerValidator = AadIssuerValidator.GetAadIssuerValidator(Authority).Validate;
        validation.EnableAadSigningKeyIssuerValidation();

        var callback = settings.Origin + client.Callback;
        options.Events.OnRedirectToIdentityProvider = context =>
        {
            var flow = (SignInFlow)context.HttpContext.Items[typeof(SignInFlow)]!;
            context.ProtocolMessage.IssuerAddress = flow.Authority + "/oauth2/v2.0/authorize";
            context.ProtocolMessage.RedirectUri = callback;
            context.ProtocolMessage.Prompt = "select_account";
            return Task.CompletedTask;
        };
        options.Events.OnAuthorizationCodeReceived = async context =>
        {
            var http = context.HttpContext;
            var flow = Sessions(http).Consume(http, context.Properties?.Items[Transaction], context.Scheme.Name);
            // Each connection owns an independent in-memory MSAL user cache, never an account selected by email.
            var builder = ConfidentialClientApplicationBuilder.Create(options.ClientId)
                .WithAuthority(flow.Authority).WithRedirectUri(callback).WithCertificate(client.Certificate);
            if (transport != null) builder.WithHttpClientFactory(transport);
            var app = builder.Build();
            var verifier = context.TokenEndpointRequest!.Parameters["code_verifier"];
            var result = await app.AcquireTokenByAuthorizationCode(connector ? [Scope(Discovery)] : [],
                    context.ProtocolMessage.Code)
                .WithPkceCodeVerifier(verifier).WithReservedScopes(connector).ExecuteAsync(http.RequestAborted);
            http.Items[typeof(Exchange)] = new Exchange(flow, app, result);
            context.HandleCodeRedemption(result.AccessToken, result.IdToken);
        };
        options.Events.OnTokenValidated = context =>
        {
            // Handled code redemption bypasses the middleware's automatic token-response protocol check.
            if (context.Nonce == null || context.TokenEndpointResponse == null) throw StudioError.Changed();
            options.ProtocolValidator.ValidateTokenResponse(new OpenIdConnectProtocolValidationContext
            {
                ClientId = options.ClientId,
                Nonce = context.Nonce,
                ProtocolMessage = context.TokenEndpointResponse,
                ValidatedIdToken = context.SecurityToken
            });
            return Task.CompletedTask;
        };
        options.Events.OnTicketReceived = async context =>
        {
            var http = context.HttpContext;
            var exchange = (Exchange)http.Items[typeof(Exchange)]!;
            try
            {
                var identity = Validate(context.Principal!, exchange.Flow.TenantId);
                if (!Guid.TryParse(exchange.Result.TenantId, out var tenant) || tenant != identity.TenantId)
                    throw StudioError.Changed();
                if (!connector) Sessions(http).SignedIn(http, exchange.Flow, identity);
                else
                {
                    var account = exchange.Result.Account ?? throw StudioError.Reconnect();
                    await Sessions(http).DiscoverAsync(exchange.Flow, new Delegation(identity, exchange.App, account),
                        http.RequestAborted);
                }
            }
            catch (Exception ex)
            {
                Sessions(http).Failed(http, exchange.Flow.Ticket, StudioError.Map(ex).Message);
            }
            context.HandleResponse();
            http.Response.Redirect("/");
        };
        options.Events.OnRemoteFailure = context =>
        {
            var message = context.Failure is StudioError or Studio.Dataverse.DataverseException
                ? StudioError.Map(context.Failure).Message
                : connector
                    ? "Customer sign-in failed or was cancelled. Verify directory membership and connector consent with your administrator."
                    : "Studio sign-in failed or was cancelled. Check your organizational account and sign-in approval.";
            Sessions(context.HttpContext).Failed(context.HttpContext, context.Properties?.Items.TryGetValue(Transaction, out var ticket) == true ? ticket : null, message);
            context.HandleResponse();
            context.Response.Redirect("/");
            return Task.CompletedTask;
        };
    }

    internal static Identity Validate(ClaimsPrincipal user, Guid? expected)
    {
        if (!Guid.TryParse(user.FindFirstValue("tid"), out var tenant) || tenant == Guid.Empty || tenant == Personal ||
            !Guid.TryParse(user.FindFirstValue("oid"), out var oid) || oid == Guid.Empty ||
            user.FindFirstValue("iss") != $"https://login.microsoftonline.com/{tenant:D}/v2.0" ||
            expected != null && tenant != expected) throw StudioError.Changed();
        var name = user.FindFirstValue("preferred_username") ?? user.FindFirstValue("name") ?? oid.ToString("D");
        return new(tenant, oid, name);
    }
}
