using Microsoft.AspNetCore.Http.Features;

namespace Studio.Web;

internal static class ApplicationEndpoints
{
    // Bind bodies after the group's tab, origin, session and CSRF checks. Only the
    // bounded verification endpoint accepts uploads. Never enable request buffering.
    public static void MapApplicationAccess(this RouteGroupBuilder api)
    {
        static Workspace Tab(HttpContext c) => (Workspace)c.Items[typeof(Workspace)]!;
        static async Task<T> Read<T>(HttpContext c) where T : class =>
            await c.Request.ReadFromJsonAsync<T>(c.RequestAborted) ?? throw StudioError.Invalid();

        api.MapPost("/applications/verify", async (HttpContext c, StudioSessions s) =>
        {
            s.RequireApplicationSetup(Tab(c));
            const int limit = 384 * 1024;
            if (c.Request.ContentLength > limit)
                throw new StudioError(413, "upload_limit", "The certificate request is too large.");
            if (c.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = limit;
            else if (c.Request.ContentLength == null) throw StudioError.Invalid();
            return await s.VerifyApplicationAsync(Tab(c), await Read<ApplicationRequest>(c), c.RequestAborted);
        }).Accepts<ApplicationRequest>("application/json").Produces<Card>();

        api.MapPost("/applications/admin", async (HttpContext c, StudioSessions s) =>
        {
            var target = await Read<AdminRequest>(c);
            return await s.ManageAsync(Tab(c), target.TenantId, target.OrganizationId, null, c.RequestAborted);
        }).Accepts<AdminRequest>("application/json");

        api.MapPost("/applications/change", async (HttpContext c, StudioSessions s) =>
        {
            var request = await Read<ChangeRequest>(c);
            return await s.ManageAsync(Tab(c), request.TenantId, request.OrganizationId,
                request.Change ?? throw StudioError.Invalid(), c.RequestAborted);
        }).Accepts<ChangeRequest>("application/json");

        api.MapPost("/applications/share", async (HttpContext c, StudioSessions s) =>
        {
            await s.OpenApplicationAsync(Tab(c), (await Read<CardRequest>(c)).Id, true, c.RequestAborted);
            return Results.NoContent();
        }).Accepts<CardRequest>("application/json").Produces(204);

        api.MapPost("/applications/forget", async (HttpContext c, StudioSessions s) =>
        {
            await s.ForgetApplicationAsync(Tab(c), (await Read<CardRequest>(c)).Id, c.RequestAborted);
            return Results.NoContent();
        }).Accepts<CardRequest>("application/json").Produces(204);
    }
}
