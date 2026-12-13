using System.Security.Claims;
using FollowUpApi.Common;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Reminders;

public static class ReminderEndpoints
{
    public static void MapReminderEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{companyId:guid}/notifications").RequireAuthorization().WithTags("Notifications");
        g.AddEndpointFilter(async (context, next) => { context.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(context); });
        g.MapGet("/", (Guid companyId, int? page, ClaimsPrincipal u, ReminderManager m, CancellationToken ct) => Handle(() => m.List(companyId, Actor(u), page ?? 1, ct)));
        g.MapGet("/status", (Guid companyId, ClaimsPrincipal u, ReminderManager m, CancellationToken ct) => Handle(() => m.Status(companyId, Actor(u), ct)));
        g.MapPost("/preferences", (Guid companyId, ReminderSettingsRequest r, ClaimsPrincipal u, ReminderManager m, CancellationToken ct) => Handle(() => m.SaveSettings(companyId, Actor(u), r, ct)));
        g.MapPost("/{id:guid}/{action}", (Guid companyId, Guid id, string action, ReminderActionRequest r, ClaimsPrincipal u, ReminderManager m, CancellationToken ct) => Handle(() => m.Act(companyId, Actor(u), id, action, r, ct)));
        g.MapPost("/subscribe", (Guid companyId, SubscribeRequest r, ClaimsPrincipal u, ReminderManager m, CancellationToken ct) => Handle(() => m.Subscribe(companyId, Actor(u), r, ct)));
        g.MapPost("/disable-push", (Guid companyId, ClaimsPrincipal u, ReminderManager m, CancellationToken ct) => Handle(() => m.Disable(companyId, Actor(u), ct)));
        app.MapPost("/api/reminders/push/resolve", async (PushReceiptRequest r, ReminderManager m, HttpContext http, CancellationToken ct) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            var result = await m.Receipt(r, ct);
            return result == null ? Results.NoContent() : Results.Ok(result);
        }).AllowAnonymous().RequireRateLimiting("push-receipt");
    }
    private static Guid Actor(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Handle(Func<Task<object>> action)
    {
        try { return Results.Ok(ApiResponse<object>.Ok(await action())); }
        catch (WorkspaceException e) { return Results.Json(ApiResponse<object>.Fail(e.Message), statusCode: e.Status); }
        catch (Exception e) when (e is DbUpdateException || DatabaseConflict.IsConcurrentWrite(e))
        { return Results.Json(ApiResponse<object>.Fail("Notification changed. Refresh and review before retrying."), statusCode: 409); }
    }
}
