using System.Security.Claims;
using FollowUpApi.Common;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Capture;

public static class CaptureEndpoints
{
    public static void MapCaptureEndpoints(this IEndpointRouteBuilder app)
    {
        var owner = app.MapGroup("/api/companies/{companyId:guid}/capture").RequireAuthorization().WithTags("Enquiry capture");
        owner.MapGet("/catalog", (Guid companyId, ClaimsPrincipal u, CaptureManager m, CancellationToken ct) => Handle(() => m.Catalog(companyId, Actor(u), ct)));
        owner.MapGet("/forms", (Guid companyId, ClaimsPrincipal u, CaptureManager m, CancellationToken ct) => Handle(() => m.Forms(companyId, Actor(u), ct)));
        owner.MapPost("/forms", (Guid companyId, FormWrite r, ClaimsPrincipal u, CaptureManager m, CancellationToken ct) => Handle(() => m.Save(companyId, Actor(u), null, r, ct)));
        owner.MapPut("/forms/{id:guid}", (Guid companyId, Guid id, FormWrite r, ClaimsPrincipal u, CaptureManager m, CancellationToken ct) => Handle(() => m.Save(companyId, Actor(u), id, r, ct)));
        owner.MapGet("/events", (Guid companyId, int? page, ClaimsPrincipal u, CaptureManager m, CancellationToken ct) => Handle(() => m.Events(companyId, Actor(u), page ?? 1, ct)));
        owner.MapPost("/events/{id:guid}/recover", (Guid companyId, Guid id, RecoveryInput r, ClaimsPrincipal u, CaptureManager m, CancellationToken ct) => Handle(() => m.Recover(companyId, Actor(u), id, r, ct)));
        var pub = app.MapGroup("/api/public/enquiry-forms/{key}").AllowAnonymous().RequireRateLimiting("capture").WithTags("Public enquiry form");
        foreach (var group in new[] { owner, pub })
            group.AddEndpointFilter(async (ctx, next) => { ctx.HttpContext.Response.Headers.CacheControl = "no-store"; ctx.HttpContext.Response.Headers["X-Content-Type-Options"] = "nosniff"; return await next(ctx); });
        pub.MapGet("/", (string key, CaptureManager m, CancellationToken ct) => Handle(() => m.Public(key, ct)));
        pub.MapPost("/submissions", (string key, CaptureInput r, CaptureManager m, CancellationToken ct) => Handle(() => m.Submit(key, r, ct)))
            .WithMetadata(new RequestSizeLimitAttribute(16384));
        pub.MapGet("/qr.svg", async (string key, CaptureManager m, CancellationToken ct) =>
        {
            try { return Results.Text(await m.Qr(key, ct), "image/svg+xml"); }
            catch (WorkspaceException ex) { return Results.Json(ApiResponse<object>.Fail(ex.Message), statusCode: ex.Status); }
        });
    }
    private static Guid Actor(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Handle(Func<Task<object>> action)
    {
        try { return Results.Ok(ApiResponse<object>.Ok(await action())); }
        catch (WorkspaceException ex) { return Results.Json(ApiResponse<object>.Fail(ex.Message), statusCode: ex.Status); }
        catch (ApplicantRuleException ex) { return Results.Json(ApiResponse<object>.Fail(ex.Message), statusCode: 400); }
        catch (Exception ex) when (ex is DbUpdateException || DatabaseConflict.IsConcurrentWrite(ex))
        { return Results.Json(ApiResponse<object>.Fail("Capture changed. Refresh or retry the same submission reference."), statusCode: 409); }
    }
}
