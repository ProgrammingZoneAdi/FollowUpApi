using System.Security.Claims;
using System.Text;
using FollowUpApi.Common;
using FollowUpApi.Features.Workspace;

namespace FollowUpApi.Features.Reporting;

public static class ReportingEndpoints
{
    private static Guid Actor(ClaimsPrincipal p) => Guid.TryParse(p.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    private static ReportFilter Filter(HttpRequest request, Guid tenant, IConfiguration config, FollowUpApi.DataContext.AppDbContext db)
    {
        var today = DateOnly.FromDateTime(InstituteTime.Window(tenant, config, DateTime.UtcNow, db).LocalDate);
        DateOnly Date(string key, DateOnly fallback) => string.IsNullOrEmpty(request.Query[key]) ? fallback : DateOnly.TryParseExact(request.Query[key], "yyyy-MM-dd", out var date) ? date : throw new WorkspaceException(400, "Use YYYY-MM-DD dates.");
        Guid? Id(string key) => string.IsNullOrEmpty(request.Query[key]) || ((key == "sourceId" || key == "counsellorId") && request.Query[key].ToString() is "unknown" or "none") ? null : Guid.TryParse(request.Query[key], out var id) ? id : throw new WorkspaceException(400, "Invalid report filter.");
        string State(string key) => request.Query[key].ToString() is "unknown" or "none" ? request.Query[key].ToString() : "all";
        return new(Date("from", today.AddDays(-29)), Date("to", today), Id("courseId"), Id("intakeId"), Id("sourceId"), Id("counsellorId"), State("sourceId"), State("counsellorId"));
    }
    public static void MapReportingEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{tenant:guid}/reports/outcomes").RequireAuthorization().WithTags("Owner outcome reporting");
        g.AddEndpointFilter(async (ctx, next) => { ctx.HttpContext.Response.Headers.CacheControl = "no-store"; try { return await next(ctx); } catch (WorkspaceException ex) { return Results.Json(new { message = ex.Message }, statusCode: ex.Status); } });
        g.MapGet("/", async (Guid tenant, HttpRequest request, ClaimsPrincipal user, OutcomeReports reports, IConfiguration config, FollowUpApi.DataContext.AppDbContext db, CancellationToken ct) =>
        {
            var page = int.TryParse(request.Query["page"], out var n) ? n : 1;
            return Results.Ok(await reports.View(tenant, Actor(user), Filter(request, tenant, config, db), request.Query["metric"].FirstOrDefault() ?? "cohort", page, ct));
        });
        g.MapGet("/export", async (Guid tenant, HttpRequest request, ClaimsPrincipal user, OutcomeReports reports, IConfiguration config, FollowUpApi.DataContext.AppDbContext db, CancellationToken ct) =>
            Results.File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(await reports.Export(tenant, Actor(user), Filter(request, tenant, config, db), request.Query["metric"].FirstOrDefault() ?? "cohort", ct))).ToArray(), "text/csv", "followup-outcomes.csv"));
    }
}
