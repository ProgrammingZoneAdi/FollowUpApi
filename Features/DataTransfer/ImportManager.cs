using System.Security.Cryptography;
using System.Text.Json;
using System.Net.Mail;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Leads;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.DataTransfer;

public sealed record MapImport(long Version, Dictionary<string, int> Columns);
public sealed record DecideImportRow(long Version, string Decision, CreateLeadRequest Request, Guid? ExistingLeadId);

public sealed class ImportManager(AppDbContext db, ICompanyAccessService access, ILeadManager leads, IConfiguration config)
{
    public static readonly string[] Fields = ["name", "phone", "email", "course", "source", "assignee", "priority"];
    private static bool Final(ImportRow r) => r.Status is "Imported" or "Linked" or "Skipped";
    public async Task Demand(Guid tenant, Guid actor, string capability, CancellationToken ct)
    {
        if (!await access.HasCapabilityAsync(tenant, actor, capability, ct)) throw new UnauthorizedAccessException("An active owner or admin membership is required.");
    }
    private async Task Lock(Guid tenant, CancellationToken ct) => await new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
    private async Task<ImportJob> Job(Guid tenant, Guid actor, Guid id, CancellationToken ct) =>
        await db.ImportJobs.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.CreatedBy == actor && x.Id == id, ct)
        ?? throw new KeyNotFoundException("Import job not found in your workspace.");

    public async Task<object> Upload(Guid tenant, Guid actor, byte[] bytes, string filename, CancellationToken ct)
    {
        await Demand(tenant, actor, "enquiries.import", ct);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(tenant, ct);
        var job = await db.ImportJobs.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.CreatedBy == actor && x.FileHash == hash, ct);
        if (job == null)
        {
            if (await db.ImportJobs.CountAsync(x => x.CompanyId == tenant && x.CreatedOn > DateTime.UtcNow.AddDays(-1), ct) >= 20)
                throw new InvalidDataException("Daily import limit reached (20 files per institute). Resume an existing job.");
            var rows = TabularFiles.Read(bytes, filename);
            job = new ImportJob { CompanyId = tenant, CreatedBy = actor, FileName = Path.GetFileName(filename)[..Math.Min(Path.GetFileName(filename).Length, 150)], FileHash = hash, HeadersJson = JsonSerializer.Serialize(rows[0]) };
            db.ImportJobs.Add(job);
            for (var i = 1; i < rows.Count; i++) db.ImportRows.Add(new ImportRow { CompanyId = tenant, JobId = job.Id, Number = i + 1, CellsJson = JsonSerializer.Serialize(rows[i]), CreatedBy = actor });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return await View(tenant, actor, job.Id, ct);
    }
    public async Task<object> List(Guid tenant, Guid actor, CancellationToken ct)
    {
        await Demand(tenant, actor, "enquiries.import", ct);
        return await db.ImportJobs.AsNoTracking().Where(x => x.CompanyId == tenant && x.CreatedBy == actor).OrderByDescending(x => x.CreatedOn).Take(30)
            .Select(x => new { x.Id, x.FileName, x.CreatedOn }).ToListAsync(ct);
    }
    public async Task<object> View(Guid tenant, Guid actor, Guid id, CancellationToken ct)
    {
        await Demand(tenant, actor, "enquiries.import", ct);
        var job = await Job(tenant, actor, id, ct);
        var rows = await db.ImportRows.AsNoTracking().Where(x => x.CompanyId == tenant && x.JobId == id).OrderBy(x => x.Number).ToListAsync(ct);
        return new { job.Id, job.FileName, job.Version, headers = JsonSerializer.Deserialize<string[]>(job.HeadersJson), fields = Fields,
            counts = new { total = rows.Count, imported = rows.Count(x => x.Status == "Imported"), linked = rows.Count(x => x.Status == "Linked"), skipped = rows.Count(x => x.Status == "Skipped"), failed = rows.Count(x => x.Status == "Failed"), ready = rows.Count(x => x.Status == "Ready"), pending = rows.Count(x => x.Status == "Pending") },
            rows = rows.Select(x => new { x.Id, x.Number, x.Version, x.Decision, x.Status, x.Error, x.LeadId, cells = JsonSerializer.Deserialize<string[]>(x.CellsJson), request = JsonSerializer.Deserialize<CreateLeadRequest>(x.RequestJson) }) };
    }
    public async Task<object> Map(Guid tenant, Guid actor, Guid id, MapImport input, CancellationToken ct)
    {
        await Demand(tenant, actor, "enquiries.import", ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var job = await Job(tenant, actor, id, ct);
        if (job.Version != input.Version) throw new ImportConflict("Import changed. Reload before mapping.");
        var headers = JsonSerializer.Deserialize<string[]>(job.HeadersJson)!;
        if (input.Columns == null || !input.Columns.ContainsKey("name") || !input.Columns.ContainsKey("phone") || input.Columns.Any(p => !Fields.Contains(p.Key) || p.Value < 0 || p.Value >= headers.Length)
            || input.Columns.Values.Distinct().Count() != input.Columns.Count) throw new InvalidDataException("Map name and phone, and use each column only once.");
        var rows = await db.ImportRows.Where(x => x.CompanyId == tenant && x.JobId == id).OrderBy(x => x.Number).ToListAsync(ct);
        if (rows.Any(Final)) throw new ImportConflict("Mapping is locked after any row is accepted or skipped. Edit unresolved rows individually.");
        var courses = await db.Courses.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active").Select(x => new { x.Id, Name = x.CourseName }).ToListAsync(ct);
        var sources = await db.LeadSources.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active").Select(x => new { x.Id, Name = x.SourceName }).ToListAsync(ct);
        var users = await db.LinkCompanyUsers.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active" && !x.User!.IsDeleted && x.User.Status == "Active").Select(x => new { Id = x.UserId, x.User!.Name }).ToListAsync(ct);
        Guid? Resolve(string value, IEnumerable<(Guid Id, string Name)> options)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var found = options.Where(x => x.Id.ToString().Equals(value, StringComparison.OrdinalIgnoreCase) || x.Name.Equals(value, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id).Distinct().ToArray();
            if (found.Length != 1) throw new InvalidDataException($"No unique active mapping for '{value}'. Select the course/source/assignee explicitly in review.");
            return found[0];
        }
        var phones = new HashSet<string>();
        foreach (var row in rows)
        {
            var cells = JsonSerializer.Deserialize<string[]>(row.CellsJson)!;
            string Get(string field) => input.Columns.TryGetValue(field, out var n) ? cells[n].Trim() : "";
            var request = new CreateLeadRequest { LeadName = Get("name"), Mobile = Get("phone"), Email = Get("email"), Priority = string.IsNullOrEmpty(Get("priority")) ? "Normal" : Get("priority"), ContactRelationship = "Self" };
            row.Error = "";
            try
            {
                request.CourseId = Resolve(Get("course"), courses.Select(x => (x.Id, x.Name)));
                request.SourceId = Resolve(Get("source"), sources.Select(x => (x.Id, x.Name)));
                request.AssignedToUserId = Resolve(Get("assignee"), users.Select(x => (x.Id, x.Name)));
                await Validate(tenant, request, ct);
                var canonical = PhoneIdentity.Parse(request.Mobile, PhoneIdentity.DefaultRegion(config)).Canonical!;
                var repeated = !phones.Add(canonical);
                var exists = await db.Leads.AnyAsync(x => x.CompanyId == tenant && !x.IsDeleted && x.ContactPoint != null && x.ContactPoint.CanonicalValue == canonical, ct);
                if (repeated || exists) row.Error = "Shared/repeated phone: review matches and choose the correct student or skip. Phone alone is not identity.";
            }
            catch (InvalidDataException e) { row.Error = e.Message; }
            row.RequestJson = JsonSerializer.Serialize(request); row.Decision = "Review"; row.Status = "Pending"; row.Version++;
        }
        job.Version++; await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return await View(tenant, actor, id, ct);
    }
    public async Task Validate(Guid tenant, CreateLeadRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.LeadName) || r.LeadName.Length > 150) throw new InvalidDataException("Student name is required (maximum 150 characters).");
        if (string.IsNullOrWhiteSpace(r.Mobile) || r.Mobile.Length > 80 || PhoneIdentity.Parse(r.Mobile, PhoneIdentity.DefaultRegion(config)).Canonical == null) throw new InvalidDataException("Enter a valid student/guardian phone with an explicit country code for overseas numbers.");
        if (!string.IsNullOrWhiteSpace(r.Email) && (r.Email.Length > 254 || !MailAddress.TryCreate(r.Email, out var mail) || mail.Address != r.Email.Trim())) throw new InvalidDataException("Enter a valid email.");
        if (!new[] { "Low", "Normal", "High", "Urgent" }.Contains(r.Priority ?? "Normal")) throw new InvalidDataException("Invalid priority.");
        if (!new[] { "Self", "Parent", "Guardian" }.Contains(r.ContactRelationship ?? "Self")) throw new InvalidDataException("Choose Self, Parent or Guardian.");
        if (r.CourseId.HasValue && !await db.Courses.AnyAsync(x => x.CompanyId == tenant && x.Id == r.CourseId && !x.IsDeleted && x.Status == "Active", ct)) throw new InvalidDataException("Course mapping is missing or inactive.");
        if (r.SourceId.HasValue && !await db.LeadSources.AnyAsync(x => x.CompanyId == tenant && x.Id == r.SourceId && !x.IsDeleted && x.Status == "Active", ct)) throw new InvalidDataException("Source mapping is missing or inactive.");
        if (r.AssignedToUserId.HasValue && !await db.LinkCompanyUsers.AnyAsync(x => x.CompanyId == tenant && x.UserId == r.AssignedToUserId && !x.IsDeleted && x.Status == "Active" && !x.User!.IsDeleted && x.User.Status == "Active", ct)) throw new InvalidDataException("Assignee mapping is missing or inactive.");
        var schedule = LeadSchedule.Validate("New", "New", r.NextFollowUpDate?.UtcDateTime, true, DateTime.UtcNow);
        if (schedule != null) throw new InvalidDataException(schedule);
    }
    public async Task<object> Decide(Guid tenant, Guid actor, Guid id, Guid rowId, DecideImportRow input, CancellationToken ct)
    {
        await Demand(tenant, actor, "enquiries.import", ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var job = await Job(tenant, actor, id, ct);
        var row = await db.ImportRows.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.JobId == id && x.Id == rowId, ct) ?? throw new KeyNotFoundException();
        if (Final(row) || row.Version != input.Version) throw new ImportConflict("Row already accepted or changed. Reload results.");
        if (!new[] { "New", "DifferentApplicant", "SameApplicant", "Link", "Skip" }.Contains(input.Decision)) throw new InvalidDataException("Choose an explicit row decision.");
        if (input.Decision is not ("Skip" or "Link"))
        {
            if (input.Request == null) throw new InvalidDataException("Row data is required.");
            await Validate(tenant, input.Request, ct);
            input.Request.ApplicantDecision = input.Decision;
            if (input.Decision == "SameApplicant" && (!input.Request.ApplicantId.HasValue || !input.Request.ApplicantVersion.HasValue)) throw new InvalidDataException("Select a current permitted applicant match.");
            if (input.Decision != "SameApplicant") { input.Request.ApplicantId = null; input.Request.ApplicantVersion = null; }
        }
        if (input.Decision == "Link" && !await db.Leads.AnyAsync(x => x.CompanyId == tenant && x.Id == input.ExistingLeadId && !x.IsDeleted, ct)) throw new InvalidDataException("Select an existing enquiry in this institute.");
        row.Decision = input.Decision; row.RequestJson = JsonSerializer.Serialize(input.Request); row.LeadId = input.Decision == "Link" ? input.ExistingLeadId : null;
        row.Status = "Ready"; row.Error = ""; row.Version++; job.Version++;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return await View(tenant, actor, id, ct);
    }
    public async Task<object> Execute(Guid tenant, Guid actor, Guid id, CancellationToken ct)
    {
        // Each bounded request processes at most 20 rows. A browser interruption leaves committed rows resumable.
        for (var i = 0; i < 20; i++)
        {
            db.ChangeTracker.Clear();
            await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
            await Demand(tenant, actor, "enquiries.import", ct); var job = await Job(tenant, actor, id, ct);
            var row = await db.ImportRows.Where(x => x.CompanyId == tenant && x.JobId == id && x.Status == "Ready").OrderBy(x => x.Number).FirstOrDefaultAsync(ct);
            if (row == null) { await tx.CommitAsync(ct); break; }
            await tx.CreateSavepointAsync("before_row", ct);
            var error = ""; var status = "Imported"; Guid? leadId = null;
            if (row.Decision == "Skip") status = "Skipped";
            else if (row.Decision == "Link")
            {
                if (await db.Leads.AnyAsync(x => x.CompanyId == tenant && x.Id == row.LeadId && !x.IsDeleted, ct)) { status = "Linked"; leadId = row.LeadId; }
                else error = "Linked enquiry no longer exists. Review the row.";
            }
            else
            {
                var request = JsonSerializer.Deserialize<CreateLeadRequest>(row.RequestJson)!;
                var result = await leads.CreateLeadAsync(tenant, actor, request, ct);
                if (result.Success) { leadId = result.Data!.LeadId; if (row.Decision == "SameApplicant") status = "Linked"; }
                else error = result.Message;
            }
            if (error.Length > 0)
            {
                await tx.RollbackToSavepointAsync("before_row", ct);
                var rowId = row.Id; db.ChangeTracker.Clear(); job = await Job(tenant, actor, id, ct);
                row = await db.ImportRows.SingleAsync(x => x.Id == rowId && x.CompanyId == tenant && x.JobId == id, ct);
                status = "Failed";
            }
            row.Status = status; row.Error = error; row.LeadId = leadId; row.Version++; row.UpdatedOn = DateTime.UtcNow;
            job.Version++; job.UpdatedOn = DateTime.UtcNow;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        return await View(tenant, actor, id, ct);
    }
    public async Task<byte[]> Errors(Guid tenant, Guid actor, Guid id, CancellationToken ct)
    {
        await Demand(tenant, actor, "enquiries.import", ct); await Job(tenant, actor, id, ct);
        var rows = await db.ImportRows.AsNoTracking().Where(x => x.CompanyId == tenant && x.JobId == id).OrderBy(x => x.Number).ToListAsync(ct);
        db.DataExportAudits.Add(new DataExportAudit { CompanyId = tenant, CreatedBy = actor, Kind = "ImportResults", RecordCount = rows.Count, FiltersJson = JsonSerializer.Serialize(new { job_id = id }) });
        await db.SaveChangesAsync(ct);
        return TabularFiles.Write(new[] { new[] { "row", "status", "decision", "enquiry_id", "error", "original_cells" } }.Concat(rows.Select(x => new[] { x.Number.ToString(), x.Status, x.Decision, x.LeadId?.ToString() ?? "", x.Error, x.CellsJson })));
    }
}
public sealed class ImportConflict(string message) : Exception(message);
