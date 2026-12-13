using System.Security.Claims;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Automations;

public static class AutomationEndpoints
{
    private static Guid Actor(ClaimsPrincipal u) => Guid.TryParse(u.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    private static async Task<IResult> Run(Func<Task<object>> action)
    {
        try { return Results.Ok(await action()); }
        catch (WorkspaceException ex) { return Results.Json(new { message = ex.Message }, statusCode: ex.Status); }
        catch (DbUpdateException) { return Results.Conflict(new { message = "Automation changed. Refresh and review before retrying." }); }
    }
    public static void MapAutomationEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{tenant:guid}/automations").RequireAuthorization().WithTags("Four follow-up automations");
        g.AddEndpointFilter(async (ctx, next) => { ctx.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(ctx); });
        g.MapGet("/", (Guid tenant, ClaimsPrincipal u, AutomationManager m, CancellationToken ct) => Run(() => m.List(tenant, Actor(u), ct)));
        g.MapPost("/{flow}", (Guid tenant, string flow, RuleWrite r, ClaimsPrincipal u, AutomationManager m, CancellationToken ct) => Run(() => m.Save(tenant, Actor(u), flow, r, ct)));
        g.MapGet("/{flow}/preview", (Guid tenant, string flow, int? page, ClaimsPrincipal u, AutomationManager m, CancellationToken ct) => Run(() => m.Preview(tenant, Actor(u), flow, page ?? 1, ct)));
        g.MapPost("/{flow}/test", (Guid tenant, string flow, TestRun r, ClaimsPrincipal u, AutomationManager m, CancellationToken ct) => Run(() => m.Test(tenant, Actor(u), flow, r, ct)));
        g.MapGet("/history", (Guid tenant, int? page, ClaimsPrincipal u, AutomationManager m, CancellationToken ct) => Run(() => m.History(tenant, Actor(u), page ?? 1, ct)));
        g.MapPost("/runs/{id:guid}/pause", (Guid tenant, Guid id, ClaimsPrincipal u, AutomationManager m, CancellationToken ct) => Run(() => m.PauseRun(tenant, Actor(u), id, ct)));
    }
}
