using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using Microsoft.Extensions.FileProviders;
using Studio.Dataverse;
using Studio.Web;

[assembly: InternalsVisibleTo("Studio.Web.Tests")]

if (args is ["--initialize-application-store"])
{
    var configuration = WebApplication.CreateBuilder(Array.Empty<string>()).Configuration;
    try
    {
        ApplicationStore.Provision(configuration["Studio:Applications:Directory"]);
        Console.WriteLine("Initialized the application policy database.");
    }
    catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException
                               or Microsoft.Data.Sqlite.SqliteException)
    {
        Console.Error.WriteLine("Initialization failed. Check Studio:Applications:Directory is an absolute, " +
            "empty, writable directory. Restore existing deployments from a trusted backup.");
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateBuilder(args);
var settings = StudioSettings.Load(builder.Configuration);
builder.WebHost.ConfigureKestrel(k => { k.AddServerHeader = false; k.Limits.MaxRequestBodySize = 64 * 1024; });
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
    o.SerializerOptions.MaxDepth = 12;
    o.SerializerOptions.AllowDuplicateProperties = false;
});
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<EnvironmentCards>();
builder.Services.AddSingleton(_ => new HttpClient(DataverseTransport.CreateHandler()) { Timeout = TimeSpan.FromSeconds(30) });
builder.Services.AddSingleton<DataverseClient>();
if (builder.Configuration.GetValue<bool?>("Studio:Applications:Enabled") ??
    (builder.Environment.IsDevelopment() && new Uri(settings.Origin).IsLoopback))
{
    builder.Services.AddSingleton<IApplicationTokens, ApplicationTokens>();
    builder.Services.AddSingleton<ApplicationStore>();
    builder.Services.AddHostedService(s => s.GetRequiredService<ApplicationStore>());
}
else
{
    builder.Services.AddSingleton<DisabledApplicationCleanup>();
}
builder.Services.AddSingleton<StudioSessions>();
builder.Services.AddHostedService(s => s.GetRequiredService<StudioSessions>());
builder.Services.AddStudioAuth(settings);
var auditEnabled = builder.Configuration.GetValue<bool>("Studio:Audit:Enabled");
if (auditEnabled)
{
    builder.Services.AddSingleton<AuditStore>();
    builder.Services.AddHostedService(s => s.GetRequiredService<AuditStore>());
    builder.Services.AddSingleton<IAuditIdentity, AuditBearer>();
    builder.Services.AddSingleton<ManagedAudit>();
}
var app = builder.Build();

app.Use(async (context, next) =>
{
    var headers = context.Response.Headers;
    headers.CacheControl = "private, no-store";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; base-uri 'none'; frame-ancestors 'none'; form-action 'self'; object-src 'none'";
    try
    {
        if (!context.Request.IsHttps || !string.Equals(settings.Origin, "https://" + context.Request.Host,
                StringComparison.OrdinalIgnoreCase)) throw StudioError.Invalid();
        await next(context);
    }
    catch (Exception ex) when (!context.Response.HasStarted)
    {
        if (context.RequestAborted.IsCancellationRequested) return;
        var error = StudioError.Map(ex);
        context.Response.StatusCode = error.Status;
        if (error.Retry is { } retry) headers.RetryAfter = retry.ToString();
        await context.Response.WriteAsJsonAsync(new { error.Code, error.Message });
    }
});

app.UseAuthentication();
var root = app.Environment.ContentRootPath;
var devClient = Path.GetFullPath(Path.Combine(root, "../Studio.Client/dist"));
var sourceRun = app.Environment.IsDevelopment() && Directory.Exists(devClient);
var client = sourceRun ? devClient : Path.Combine(root, "wwwroot");
if (Directory.Exists(client))
{
    var provider = new PhysicalFileProvider(client);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = provider });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = provider });
}
app.MapGet("/docs/Live-Setup.md", () =>
{
    var path = Path.GetFullPath(Path.Combine(root, sourceRun
        ? "../../docs/Live-Setup.md" : "docs/Live-Setup.md"));
    return File.Exists(path) ? Results.File(path, "text/plain; charset=utf-8") : Results.NotFound();
});
app.MapGet("/consent/{appName}", () => Results.Text("Studio does not grant consent here. Start a new sign-in to verify access."));
app.MapGet("/api/v1/session", (HttpContext c, StudioSessions sessions) => sessions.Describe(sessions.Resolve(c, bootstrap: true)));
app.MapGet("/api/v1/auth/challenge/{ticket}", StudioAuth.Challenge);

var api = app.MapGroup("/api/v1");
api.AddEndpointFilter(async (invocation, next) =>
{
    var http = invocation.HttpContext;
    var sessions = http.RequestServices.GetRequiredService<StudioSessions>();
    http.Items[typeof(Workspace)] = sessions.Resolve(http, anonymous: http.Request.Path == "/api/v1/auth/login");
    if (!http.Request.HasJsonContentType()) throw StudioError.Invalid();
    return await next(invocation);
});
static Workspace Tab(HttpContext c) => (Workspace)c.Items[typeof(Workspace)]!;
static string Scope(HttpContext c) => c.Request.Headers["X-Studio-Scope"].ToString();
static object RedirectTo(SignInFlow flow) => new { redirect = "/api/v1/auth/challenge/" + flow.Ticket };

api.MapApplicationAccess();
if (auditEnabled) app.MapAudit(api);
api.MapPost("/auth/login", (HttpContext c, StudioSessions s) => RedirectTo(s.Begin(Tab(c), null)));
api.MapPost("/auth/logout", (HttpContext c, StudioSessions s) => { s.Logout(Tab(c), c); return Results.NoContent(); });
api.MapPost("/environments/begin", (HttpContext c, StudioSessions s, BeginRequest request) =>
    RedirectTo(s.Begin(Tab(c), request)));
api.MapPost("/environments/verify", (HttpContext c, StudioSessions s, CardRequest request) =>
    s.VerifyAsync(Tab(c), request.Id, c.RequestAborted));
api.MapPost("/environments/open", async (HttpContext c, StudioSessions s, CardRequest request) =>
{
    await s.ActivateAsync(Tab(c), request.Id, c.RequestAborted);
    return Results.NoContent();
});
api.MapPost("/environments/cancel", (HttpContext c, StudioSessions s) =>
    { s.Cancel(Tab(c)); return Results.NoContent(); });
api.MapPost("/environments/disconnect", (HttpContext c, StudioSessions s) =>
    { s.Cancel(Tab(c), true); return Results.NoContent(); });
api.MapPost("/environments/forget", (HttpContext c, StudioSessions s, CardRequest request) =>
    { s.Forget(Tab(c), request.Id); return Results.NoContent(); });
api.MapPost("/traces/search", (HttpContext c, StudioSessions s, SearchRequest request) =>
    s.SearchAsync(Tab(c), Scope(c), request, c.RequestAborted));
api.MapPost("/traces/open", (HttpContext c, StudioSessions s, OpenRequest request) =>
    s.OpenAsync(Tab(c), Scope(c), request, c.RequestAborted));
api.MapPost("/traces/detail", (HttpContext c, StudioSessions s, DetailRequest request) =>
    s.DetailAsync(Tab(c), Scope(c), request, c.RequestAborted));

app.Run();
public partial class Program;
