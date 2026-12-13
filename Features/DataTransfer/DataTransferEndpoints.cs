using System.Security.Claims;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.DataTransfer;

public static class DataTransferEndpoints
{
    public static void MapDataTransferEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{companyId:guid}/data").RequireAuthorization().WithTags("Import and export");
        g.AddEndpointFilter(async (context, next) =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            return await next(context);
        });
        g.MapGet("/imports", (Guid companyId, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Handle(async () => await m.List(companyId, Actor(user), ct)));
        g.MapPost("/imports", (Guid companyId, ClaimsPrincipal user, HttpRequest request, ImportManager m, CancellationToken ct) => Handle(async () =>
        {
            await m.Demand(companyId, Actor(user), "enquiries.import", ct);
            // Raw body avoids multipart buffering and permits a strict streaming byte limit.
            if (request.ContentLength > TabularFiles.MaxBytes) throw new InvalidDataException("Maximum file size is 5 MB.");
            using var stream = new MemoryStream(); var buffer = new byte[8192]; int read;
            while ((read = await request.Body.ReadAsync(buffer, ct)) > 0)
            {
                if (stream.Length + read > TabularFiles.MaxBytes) throw new InvalidDataException("Maximum file size is 5 MB.");
                await stream.WriteAsync(buffer.AsMemory(0, read), ct);
            }
            return await m.Upload(companyId, Actor(user), stream.ToArray(), request.Query["filename"].ToString(), ct);
        }));
        g.MapGet("/imports/{id:guid}", (Guid companyId, Guid id, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Handle(async () => await m.View(companyId, Actor(user), id, ct)));
        g.MapPost("/imports/{id:guid}/map", (Guid companyId, Guid id, MapImport input, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Handle(async () => await m.Map(companyId, Actor(user), id, input, ct)));
        g.MapPut("/imports/{id:guid}/rows/{rowId:guid}", (Guid companyId, Guid id, Guid rowId, DecideImportRow input, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Handle(async () => await m.Decide(companyId, Actor(user), id, rowId, input, ct)));
        g.MapPost("/imports/{id:guid}/execute", (Guid companyId, Guid id, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Handle(async () => await m.Execute(companyId, Actor(user), id, ct)));
        g.MapGet("/imports/{id:guid}/report", (Guid companyId, Guid id, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Download(async () => await m.Errors(companyId, Actor(user), id, ct), "import-results.csv"));
        g.MapGet("/template", (Guid companyId, ClaimsPrincipal user, ImportManager m, CancellationToken ct) => Download(async () =>
        {
            await m.Demand(companyId, Actor(user), "enquiries.import", ct);
            return TabularFiles.Write([ImportManager.Fields, ["Example student (replace)", "9876543210", "", "", "", "", "Normal"]]);
        }, "enquiry-import-template.csv"));
        g.MapGet("/export", (Guid companyId, ClaimsPrincipal user, HttpRequest request, AppDbContext db, ImportManager m, CancellationToken ct) => Download(async () =>
        {
            await m.Demand(companyId, Actor(user), "enquiries.export", ct);
            var search = request.Query["search"].ToString().Trim(); var status = request.Query["status"].ToString();
            if (search.Length > 150) throw new InvalidDataException("Search is limited to 150 characters.");
            if (status.Length > 0 && !new[] { "New", "Contacted", "Follow-up", "Qualified", "Won", "Lost" }.Contains(status)) throw new InvalidDataException("Invalid export status.");
            var query = db.Leads.AsNoTracking().Where(x => x.CompanyId == companyId && !x.IsDeleted);
            if (search.Length > 0) query = query.Where(x => x.LeadName.Contains(search) || x.Mobile.Contains(search) || x.Email.Contains(search));
            if (status.Length > 0) query = query.Where(x => x.Status == status);
            foreach (var filter in new[] { "course", "source", "assignee" })
            {
                var raw = request.Query[filter].ToString(); if (raw.Length == 0) continue;
                if (!Guid.TryParse(raw, out var id)) throw new InvalidDataException("Invalid " + filter + " filter.");
                query = filter switch { "course" => query.Where(x => x.CourseId == id), "source" => query.Where(x => x.SourceId == id), _ => query.Where(x => x.AssignedToUserId == id) };
            }
            var records = await query.OrderBy(x => x.Id).Take(5001).ToListAsync(ct);
            if (records.Count > 5000) throw new InvalidDataException("Export exceeds 5,000 enquiries. Narrow the filters.");
            var ids = records.Select(x => x.Id).ToArray();
            var activities = await db.LeadFollowUps.AsNoTracking().Where(x => x.CompanyId == companyId && !x.IsDeleted && ids.Contains(x.LeadId)).OrderBy(x => x.Id).Take(20001)
                .Select(x => new { x.Id, x.LeadId }).ToListAsync(ct);
            var histories = await db.LeadStatusHistories.AsNoTracking().Where(x => x.CompanyId == companyId && !x.IsDeleted && ids.Contains(x.LeadId)).OrderBy(x => x.Id).Take(20001)
                .Select(x => new { x.Id, x.LeadId }).ToListAsync(ct);
            if (activities.Count > 20000 || histories.Count > 20000) throw new InvalidDataException("Activity reference limit exceeded. Narrow the export filters.");
            var followupLookup = activities.ToLookup(x => x.LeadId);
            var historyLookup = histories.ToLookup(x => x.LeadId);
            var csv = TabularFiles.Write(new[] { new[] { "enquiry_id", "applicant_id", "name", "phone", "email", "course_id", "source_id", "assignee_id", "status", "priority", "next_action_utc", "followup_ids", "status_history_ids" } }
                .Concat(records.Select(x => new[] { x.Id.ToString(), x.ApplicantId?.ToString() ?? "", x.LeadName, x.Mobile, x.Email, x.CourseId?.ToString() ?? "", x.SourceId?.ToString() ?? "", x.AssignedToUserId?.ToString() ?? "", x.Status, x.Priority, x.NextFollowUpDate?.ToString("O") ?? "", string.Join(";", followupLookup[x.Id].Select(a => a.Id)), string.Join(";", historyLookup[x.Id].Select(a => a.Id)) })));
            db.DataExportAudits.Add(new DataExportAudit { CompanyId = companyId, CreatedBy = Actor(user), RecordCount = records.Count, FiltersJson = JsonSerializer.Serialize(request.Query.ToDictionary(x => x.Key, x => x.Value.ToString())) });
            await db.SaveChangesAsync(ct);
            return csv;
        }, "enquiries.csv"));
    }
    private static Guid Actor(ClaimsPrincipal p) => Guid.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Handle(Func<Task<object>> action)
    {
        try { return Results.Ok(ApiResponse<object>.Ok(await action())); }
        catch (Exception e) when (Known(e)) { return Error(e); }
    }
    private static async Task<IResult> Download(Func<Task<byte[]>> action, string name)
    {
        try { return Results.File(await action(), "text/csv; charset=utf-8", name); }
        catch (Exception e) when (Known(e)) { return Error(e); }
    }
    private static bool Known(Exception e) => e is UnauthorizedAccessException or KeyNotFoundException or InvalidDataException or ImportConflict or DbUpdateException or System.Xml.XmlException or Microsoft.VisualBasic.FileIO.MalformedLineException or System.Text.DecoderFallbackException or OverflowException;
    private static IResult Error(Exception e) => Results.Json(ApiResponse<object>.Fail(e is DbUpdateException ? "Data changed. Reload the import before retrying." : e is InvalidDataException or ImportConflict or UnauthorizedAccessException ? e.Message : "Invalid file or unavailable record. Check the file and reload."),
        statusCode: e is UnauthorizedAccessException ? 403 : e is KeyNotFoundException ? 404 : e is ImportConflict or DbUpdateException ? 409 : 400);
}
