using System.Security.Claims;
using FollowUpApi.Common;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Education;

public static class EducationEndpoints
{
    public static void MapEducationEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{companyId:guid}/education").RequireAuthorization().WithTags("Intakes, demos and admissions");
        g.AddEndpointFilter(async (context, next) => { context.HttpContext.Response.Headers.CacheControl = "no-store"; return await next(context); });
        g.MapGet("/catalog", (Guid companyId, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Catalog(companyId, Actor(u), ct)));
        g.MapGet("/week", (Guid companyId, DateOnly start, bool? recovery, int? page, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Week(companyId, Actor(u), start, recovery ?? false, page ?? 1, ct)));
        g.MapPost("/intakes", (Guid companyId, IntakeWrite r, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.SaveIntake(companyId, Actor(u), null, r, ct)));
        g.MapPost("/intakes/{id:guid}", (Guid companyId, Guid id, IntakeWrite r, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.SaveIntake(companyId, Actor(u), id, r, ct)));
        g.MapGet("/enquiries/{id:guid}", (Guid companyId, Guid id, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Detail(companyId, Actor(u), id, ct)));
        g.MapPost("/enquiries/{id:guid}/plan", (Guid companyId, Guid id, PlanWrite r, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Plan(companyId, Actor(u), id, r, ct)));
        g.MapPost("/enquiries/{id:guid}/admission", (Guid companyId, Guid id, AdmissionWrite r, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.SaveAdmission(companyId, Actor(u), id, r, ct)));
        g.MapGet("/demos", (Guid companyId, DateTimeOffset from, DateTimeOffset to, bool? recovery, int? page, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Agenda(companyId, Actor(u), from, to, recovery ?? false, page ?? 1, ct)));
        g.MapPost("/demos", (Guid companyId, DemoWrite r, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Book(companyId, Actor(u), null, r, ct)));
        g.MapPost("/demos/{id:guid}", (Guid companyId, Guid id, DemoWrite r, ClaimsPrincipal u, EducationManager m, CancellationToken ct) => Handle(() => m.Book(companyId, Actor(u), id, r, ct)));
    }
    private static Guid Actor(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Handle(Func<Task<object>> action)
    {
        try { return Results.Ok(ApiResponse<object>.Ok(await action())); }
        catch (WorkspaceException e) { return Results.Json(ApiResponse<object>.Fail(e.Message), statusCode: e.Status); }
        catch (Exception e) when (e is DbUpdateException || DatabaseConflict.IsConcurrentWrite(e))
        { return Results.Json(ApiResponse<object>.Fail("Record changed. Reload and review before retrying."), statusCode: 409); }
    }
}
