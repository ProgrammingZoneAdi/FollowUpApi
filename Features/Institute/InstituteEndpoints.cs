using System.Security.Claims;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FollowUpApi.Features.Institute;

public static class InstituteEndpoints
{
    private static Guid Actor(ClaimsPrincipal p) => Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    private static async Task<IResult> Run(Func<Task<object>> action)
    {
        try { return Results.Ok(await action()); }
        catch (WorkspaceException ex) { return Results.Json(new { message = ex.Message }, statusCode: ex.Status); }
        catch (Exception ex) when (FollowUpApi.Common.DatabaseConflict.IsConcurrentWrite(ex)) { return Results.Conflict(new { message = "Concurrent update. Refresh and review the handover preview before retrying." }); }
        catch (DbUpdateException) { return Results.Conflict(new { message = "Work changed during this operation. Refresh the preview and review before retrying." }); }
        catch (PostgresException ex) when (ex.SqlState is "40001" or "40P01") { return Results.Conflict(new { message = "Concurrent update. Refresh and review the handover preview." }); }
    }
    public static void MapInstituteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/account/memberships", (ClaimsPrincipal p, HttpContext context, InstituteManager m, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Run(() => m.Memberships(Actor(p), ct));
        }).RequireAuthorization();
        var g = app.MapGroup("/api/companies/{tenant:guid}/setup").RequireAuthorization().WithTags("Institute setup and handover");
        g.AddEndpointFilter(async (context, next) => { context.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(context); });
        g.MapGet("/", (Guid tenant, ClaimsPrincipal p, InstituteManager m, CancellationToken ct) => Run(() => m.Checklist(tenant, Actor(p), ct)));
        g.MapPost("/", (Guid tenant, SetupWrite r, ClaimsPrincipal p, InstituteManager m, CancellationToken ct) => Run(() => m.Save(tenant, Actor(p), r, ct)));
        g.MapGet("/handover/{target:guid}", (Guid tenant, Guid target, ClaimsPrincipal p, InstituteManager m, CancellationToken ct) => Run(() => m.Preview(tenant, Actor(p), target, ct)));
        g.MapPost("/handover/{target:guid}", (Guid tenant, Guid target, HandoverWrite r, ClaimsPrincipal p, InstituteManager m, CancellationToken ct) => Run(() => m.Handover(tenant, Actor(p), target, r, ct)));
    }
}
