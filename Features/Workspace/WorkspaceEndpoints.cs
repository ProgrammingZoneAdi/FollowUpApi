using System.Security.Claims;
using FollowUpApi.Common;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Workspace;

public static class WorkspaceEndpoints
{
    public static void MapWorkspaceEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{companyId:guid}/workspace").RequireAuthorization().WithTags("Daily workspace");
        g.AddEndpointFilter(async (context, next) => { context.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(context); });
        g.MapGet("/today", (Guid companyId, ClaimsPrincipal user, WorkspaceManager manager, string? queue, int? page, string? search, CancellationToken ct) => Handle(() => manager.Today(companyId, Actor(user), queue ?? "late-today", page ?? 1, search, ct)));
        g.MapPost("/enquiries/{leadId:guid}/outcome", (Guid companyId, Guid leadId, ClaimsPrincipal user, WorkspaceManager manager, OutcomeRequest input, CancellationToken ct) => Handle(() => manager.Record(companyId, Actor(user), leadId, input, ct)));
        g.MapGet("/enquiries/{leadId:guid}/contact", (Guid companyId, Guid leadId, ClaimsPrincipal user, WorkspaceManager manager, CancellationToken ct) => Handle(() => manager.Contact(companyId, Actor(user), leadId, ct)));
        g.MapGet("/enquiries/{leadId:guid}/timeline", (Guid companyId, Guid leadId, ClaimsPrincipal user, WorkspaceManager manager, int? page, DateTimeOffset? before, CancellationToken ct) => Handle(() => manager.Timeline(companyId, Actor(user), leadId, page ?? 1, before, ct)));
    }
    private static Guid Actor(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Handle(Func<Task<object>> action)
    {
        try { return Results.Ok(ApiResponse<object>.Ok(await action())); }
        catch (WorkspaceException e) { return Results.Json(ApiResponse<object>.Fail(e.Message), statusCode: e.Status); }
        catch (Exception e) when (e is DbUpdateException || DatabaseConflict.IsConcurrentWrite(e))
        { return Results.Json(ApiResponse<object>.Fail("Enquiry changed while saving. Reload and review your preserved draft before retrying."), statusCode: 409); }
    }
}
