using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Education;

public sealed record IntakeWrite(Guid RequestKey, Guid CourseId, string Name, DateOnly StartsOn, DateOnly? EndsOn, string State, int DemoCapacity, long Version);
public sealed record PlanWrite(Guid RequestKey, Guid IntakeId, string Stage, DateTimeOffset ExpectedUpdatedOn);
public sealed record DemoWrite(Guid RequestKey, Guid LeadId, Guid IntakeId, Guid CounsellorId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Location, string Outcome, long Version);
public sealed record AdmissionWrite(Guid RequestKey, Guid ApplicantId, Guid IntakeId, long AgreedFeePaise, bool Confirm, DateOnly? AdmissionDate, long Version);

public sealed class EducationManager(AppDbContext db, ICompanyAccessService access, IConfiguration config)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static string Json(object? value) => JsonSerializer.Serialize(value, JsonOptions);
    private static void Require(bool condition, string message, int status = 400) { if (!condition) throw new WorkspaceException(status, message); }
    private async Task<bool> Access(Guid tenant, Guid actor, bool admin, CancellationToken ct)
    {
        var check = await access.CheckAccessAsync(tenant, actor, admin ? ["Owner", "Admin"] : ["Owner", "Admin", "Counsellor", "Staff"], ct);
        Require(check.Status == CompanyAccessStatus.Granted, "You do not have permission for this action.", 403);
        return ApplicantCompatibility.Manager(check.Role);
    }
    private IQueryable<Lead> Visible(Guid tenant, Guid actor, bool manager) => db.Leads.Where(x => x.CompanyId == tenant && !x.IsDeleted && (manager || x.AssignedToUserId == actor));
    private async Task<Lead> Lead(Guid tenant, Guid actor, Guid id, bool manager, CancellationToken ct)
        => await Visible(tenant, actor, manager).SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new WorkspaceException(404, "Enquiry not found.");

    private async Task<object> Write(Guid tenant, Guid actor, Guid? leadId, bool admin, Guid key, object request, string operation,
        Func<bool, Task<(object Result, EducationEvent Event)>> action, CancellationToken ct)
    {
        Require(key != Guid.Empty, "A request key is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
        var manager = await Access(tenant, actor, admin, ct);
        if (leadId.HasValue) await Lead(tenant, actor, leadId.Value, manager, ct);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(operation + Json(request))));
        var prior = await db.EducationEvents.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.RequestKey == key, ct);
        if (prior != null)
        {
            Require(prior.CreatedBy == actor && prior.RequestHash == hash && prior.LeadId == leadId, "Retry key already used for another operation.", 409);
            return JsonSerializer.Deserialize<JsonElement>(prior.ResultJson);
        }
        var (result, audit) = await action(manager);
        audit.CompanyId = tenant; audit.CreatedBy = actor; audit.LeadId = leadId;
        audit.RequestKey = key; audit.RequestHash = hash; audit.ResultJson = Json(result);
        db.EducationEvents.Add(audit);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
    private async Task<CourseIntake> Intake(Guid tenant, Guid id, Guid? courseId, bool active, CancellationToken ct)
    {
        var intake = await db.CourseIntakes.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && !x.IsDeleted, ct);
        Require(intake != null && intake.CourseId == courseId, "Choose an intake for the enquiry's course.");
        Require(!active || intake!.State == "Active", "This intake is closed; historical records remain available.");
        return intake!;
    }
    public async Task<object> Catalog(Guid tenant, Guid actor, CancellationToken ct)
    {
        var manager = await Access(tenant, actor, false, ct);
        return new { manager, stages = EducationTransition.Projection.Keys.Where(x => x is not ("Admitted" or "Admission pending")),
            courses = await db.Courses.Where(x => x.CompanyId == tenant && !x.IsDeleted).Select(x => new { x.Id, name = x.CourseName, x.Status }).ToListAsync(ct),
            intakes = await db.CourseIntakes.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted).OrderByDescending(x => x.StartsOn).ToListAsync(ct),
            counsellors = await db.LinkCompanyUsers.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active" && x.User != null && !x.User.IsDeleted && x.User.Status == "Active")
                .Select(x => new { id = x.UserId, name = x.User!.Name }).Distinct().ToListAsync(ct) };
    }
    public Task<object> SaveIntake(Guid tenant, Guid actor, Guid? id, IntakeWrite r, CancellationToken ct) => Write(tenant, actor, null, true, r.RequestKey, r, "intake:" + id, async _ =>
    {
        Require(!string.IsNullOrWhiteSpace(r.Name) && r.Name.Length <= 120 && r.DemoCapacity is >= 1 and <= 500 && r.State is "Active" or "Closed" && (!r.EndsOn.HasValue || r.EndsOn >= r.StartsOn), "Check intake name, dates, state and capacity (1–500).");
        Require(await db.Courses.AnyAsync(x => x.CompanyId == tenant && x.Id == r.CourseId && !x.IsDeleted, ct), "Course not found.");
        var item = id.HasValue ? await db.CourseIntakes.SingleOrDefaultAsync(x => x.Id == id && x.CompanyId == tenant, ct) : new CourseIntake { CompanyId = tenant, CourseId = r.CourseId, CreatedBy = actor };
        Require(item != null, "Intake not found.", 404);
        Require(!id.HasValue || item!.Version == r.Version, "Intake changed. Reload before editing.", 409);
        Require(!id.HasValue || item!.CourseId == r.CourseId, "An intake cannot be moved to another course.");
        var before = Json(item);
        if (id.HasValue && r.DemoCapacity < item!.DemoCapacity)
        {
            var largest = await db.DemoBookings.Where(x => x.CompanyId == tenant && x.IntakeId == id && x.Outcome != "Cancelled")
                .GroupBy(x => new { x.StartsAt, x.EndsAt, x.CounsellorId, x.Location }).Select(g => g.Count()).ToListAsync(ct);
            Require(largest.All(x => x <= r.DemoCapacity), "Capacity cannot be lower than existing session bookings.", 409);
        }
        item!.Name = r.Name.Trim(); item.StartsOn = r.StartsOn; item.EndsOn = r.EndsOn; item.State = r.State; item.DemoCapacity = r.DemoCapacity;
        if (id.HasValue) item.Version++; else db.CourseIntakes.Add(item);
        item.UpdatedOn = DateTime.UtcNow; item.UpdatedBy = actor;
        return ((object)item, new EducationEvent { EntityId = item.Id, Version = item.Version, Kind = "Intake", Description = "Intake " + item.Name + " · " + item.State, BeforeJson = before, AfterJson = Json(item) });
    }, ct);

    public async Task<object> Detail(Guid tenant, Guid actor, Guid id, CancellationToken ct)
    {
        var manager = await Access(tenant, actor, false, ct);
        var lead = await Lead(tenant, actor, id, manager, ct);
        var admission = await db.Admissions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == id, ct);
        return new { leadId = id, lead.LeadName, lead.CourseId, lead.IntakeId, lead.ApplicantId, lead.Status, lead.NextFollowUpDate,
            expectedUpdatedOn = lead.UpdatedOn ?? lead.CreatedOn, stage = EducationTransition.Display(lead, admission), admission, manager,
            payment = "Not tracked here; admission and fees are not payment evidence.",
            bookings = await db.DemoBookings.AsNoTracking().Where(x => x.CompanyId == tenant && x.LeadId == id).OrderByDescending(x => x.StartsAt).ToListAsync(ct) };
    }
    public Task<object> Plan(Guid tenant, Guid actor, Guid id, PlanWrite r, CancellationToken ct) => Write(tenant, actor, id, false, r.RequestKey, r, "plan", async manager =>
    {
        var lead = await Lead(tenant, actor, id, manager, ct);
        Require(LeadSchedule.VersionMatches(r.ExpectedUpdatedOn.UtcDateTime, lead.UpdatedOn ?? lead.CreatedOn), "Enquiry changed. Reload and review your draft.", 409);
        Require(!string.IsNullOrWhiteSpace(r.Stage) && EducationTransition.Projection.ContainsKey(r.Stage) && r.Stage is not ("Admitted" or "Admission pending"), "Use admission actions for verified admission stages.");
        Require(r.Stage != "Demo attended" || await db.DemoBookings.AnyAsync(x => x.CompanyId == tenant && x.LeadId == id && x.IntakeId == r.IntakeId && x.Outcome == "Attended", ct), "Record demo attendance for this intake before selecting Demo attended.");
        Require(!await db.Admissions.AnyAsync(x => x.CompanyId == tenant && x.LeadId == id, ct), "Admission already exists. Create a separate returning enquiry for another intake.", 409);
        await Intake(tenant, r.IntakeId, lead.CourseId, lead.IntakeId != r.IntakeId, ct);
        var before = Json(new { lead.IntakeId, lead.EducationStage, lead.Status });
        lead.IntakeId = r.IntakeId; EducationTransition.Apply(db, lead, r.Stage, actor);
        return ((object)new { lead.IntakeId, lead.EducationStage, lead.Status }, new EducationEvent { EntityId = id, Kind = "Education stage", Description = "Stage: " + r.Stage, BeforeJson = before, AfterJson = Json(lead) });
    }, ct);

    public async Task<object> Agenda(Guid tenant, Guid actor, DateTimeOffset from, DateTimeOffset to, bool recovery, int page, CancellationToken ct)
    {
        var manager = await Access(tenant, actor, false, ct);
        Require(to > from && to - from <= TimeSpan.FromDays(32) && page is >= 1 and <= 100000, "Choose a period up to 32 days and a valid page.");
        var leads = Visible(tenant, actor, manager);
        var query = from booking in db.DemoBookings.AsNoTracking() join lead in leads on booking.LeadId equals lead.Id
                    join intake in db.CourseIntakes on booking.IntakeId equals intake.Id
                    join course in db.Courses on booking.CourseId equals course.Id
                    join user in db.AppUsers on booking.CounsellorId equals user.Id
                    where booking.CompanyId == tenant && !booking.IsDeleted && (recovery ? booking.Outcome == "No-show" : booking.StartsAt >= @from.UtcDateTime && booking.StartsAt < to.UtcDateTime)
                    select new { booking, student = lead.LeadName, course = course.CourseName, intake = intake.Name, counsellor = user.Name, nextAction = lead.NextFollowUpDate, stage = lead.EducationStage, leadStatus = lead.Status };
        return new { total = await query.CountAsync(ct), page, timeZone = InstituteTime.Window(tenant, config, DateTime.UtcNow, db).Zone,
            rows = await query.OrderBy(x => x.booking.StartsAt).ThenBy(x => x.booking.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct) };
    }
    public Task<object> Week(Guid tenant, Guid actor, DateOnly start, bool recovery, int page, CancellationToken ct)
    {
        Require(start.Year is >= 2000 and <= 2100, "Choose a week between 2000 and 2100.");
        var zone = TimeZoneInfo.FindSystemTimeZoneById(InstituteTime.Window(tenant, config, DateTime.UtcNow, db).Zone);
        var local = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        return Agenda(tenant, actor, TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeZoneInfo.ConvertTimeToUtc(local.AddDays(7), zone), recovery, page, ct);
    }
    public Task<object> Book(Guid tenant, Guid actor, Guid? id, DemoWrite r, CancellationToken ct) => Write(tenant, actor, r.LeadId, false, r.RequestKey, r, "demo:" + id, async manager =>
    {
        var lead = await Lead(tenant, actor, r.LeadId, manager, ct);
        var old = id.HasValue ? await db.DemoBookings.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && x.LeadId == lead.Id, ct) : null;
        Require(!id.HasValue || old != null, "Booking not found.", 404);
        Require(old == null || old.Version == r.Version, "Booking changed. Reload and review before saving.", 409);
        Require(r.Outcome is "Booked" or "Attended" or "No-show" or "Cancelled", "Choose a valid demo outcome.");
        Require(old != null || r.Outcome == "Booked", "Create a booking before recording attendance.");
        Require(old == null || old.Outcome == "Booked" || old.Outcome == "No-show" && r.Outcome is "Booked" or "Cancelled", "This demo is final. Create a new booking for a new demo.", 409);
        var intake = await Intake(tenant, r.IntakeId, lead.CourseId, r.Outcome == "Booked", ct);
        Require(lead.IntakeId == r.IntakeId || old != null && old.IntakeId == r.IntakeId, "Select this intake on the enquiry first.");
        Require(!string.IsNullOrWhiteSpace(r.Location) && r.Location.Length <= 500, "Add a location or meeting link (up to 500 characters).");
        Require(r.EndsAt > r.StartsAt && r.EndsAt - r.StartsAt <= TimeSpan.FromHours(8), "Demo duration must be positive and at most 8 hours.");
        if (r.Outcome == "Booked")
        {
            Require(lead.Status is not ("Won" or "Lost"), "Reopen the enquiry before booking a demo.");
            Require(r.StartsAt > DateTimeOffset.UtcNow, "Choose a future demo time.");
            var counsellor = await access.CheckAccessAsync(tenant, r.CounsellorId, ["Owner", "Admin", "Counsellor", "Staff"], ct);
            Require(counsellor.Status == CompanyAccessStatus.Granted && (manager || r.CounsellorId == actor), "Choose an active permitted counsellor.", 403);
            var overlaps = await db.DemoBookings.Where(x => x.CompanyId == tenant && x.Id != id && x.Outcome != "Cancelled" && x.StartsAt < r.EndsAt.UtcDateTime && x.EndsAt > r.StartsAt.UtcDateTime).ToListAsync(ct);
            Require(!overlaps.Any(x => x.LeadId == lead.Id), "This enquiry already has an overlapping demo.", 409);
            var assigned = overlaps.Where(x => x.CounsellorId == r.CounsellorId).ToList();
            Require(assigned.All(x => x.IntakeId == r.IntakeId && x.StartsAt == r.StartsAt.UtcDateTime && x.EndsAt == r.EndsAt.UtcDateTime && x.Location == r.Location.Trim()), "Counsellor has another overlapping appointment.", 409);
            Require(assigned.Count < intake.DemoCapacity, "This demo session is full.", 409);
        }
        else
        {
            Require(old != null && old.IntakeId == r.IntakeId && old.CounsellorId == r.CounsellorId && old.StartsAt == r.StartsAt.UtcDateTime && old.EndsAt == r.EndsAt.UtcDateTime && old.Location == r.Location.Trim(), "Change the schedule using reschedule, separately from attendance.");
            Require(r.Outcome == "Cancelled" || r.StartsAt <= DateTimeOffset.UtcNow, "Attendance can only be recorded after the demo starts.");
        }
        var booking = old ?? new DemoBooking { CompanyId = tenant, LeadId = lead.Id, CourseId = lead.CourseId!.Value, CreatedBy = actor };
        var before = old == null ? "null" : Json(old);
        booking.IntakeId = r.IntakeId; booking.CounsellorId = r.CounsellorId; booking.StartsAt = r.StartsAt.UtcDateTime; booking.EndsAt = r.EndsAt.UtcDateTime;
        booking.Location = r.Location.Trim(); booking.Outcome = r.Outcome; booking.UpdatedOn = DateTime.UtcNow; booking.UpdatedBy = actor;
        if (old == null) db.DemoBookings.Add(booking); else booking.Version++;
        // Attendance and sales/admission stages deliberately remain separate facts.
        return ((object)booking, new EducationEvent { EntityId = booking.Id, Version = booking.Version, Kind = "Demo", Description = $"Demo {booking.Outcome} · {booking.StartsAt:O} to {booking.EndsAt:O} · {booking.Location} · schedule version {booking.Version}", BeforeJson = before, AfterJson = Json(booking) });
    }, ct);

    public Task<object> SaveAdmission(Guid tenant, Guid actor, Guid id, AdmissionWrite r, CancellationToken ct) => Write(tenant, actor, id, true, r.RequestKey, r, "admission", async manager =>
    {
        var lead = await Lead(tenant, actor, id, manager, ct);
        Require(lead.ApplicantId == r.ApplicantId && await db.Applicants.AnyAsync(x => x.Id == r.ApplicantId && x.CompanyId == tenant && !x.IsDeleted && x.MergedIntoId == null, ct), "Review the applicant identity before admission.");
        var existing = await db.Admissions.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == id, ct);
        await Intake(tenant, r.IntakeId, lead.CourseId, existing == null, ct);
        Require(lead.IntakeId == r.IntakeId, "Admission intake must match the enquiry.");
        Require(r.AgreedFeePaise is >= 0 and <= 10000000000, "Fee must be INR minor units between zero and 10 crore rupees.");
        Require(existing == null ? r.Version == 0 : existing.Version == r.Version, "Admission changed. Reload before saving.", 409);
        Require(existing?.State != "Confirmed", "Confirmed admission is immutable here; finance corrections arrive in Feature 10.", 409);
        if (existing != null && await db.FeeAccounts.AnyAsync(x => x.CompanyId == tenant && x.AdmissionId == existing.Id, ct))
            Require(existing.AgreedFeePaise == r.AgreedFeePaise && existing.ApplicantId == r.ApplicantId && existing.IntakeId == r.IntakeId,
                "A ledger already exists. Preserve its admission commitment; use audited fee charges/credits for corrections.", 409);
        Require(!r.Confirm || r.AdmissionDate.HasValue && r.AdmissionDate.Value <= DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(InstituteTime.Window(tenant, config, DateTime.UtcNow, db).Zone))), "Choose an admission date no later than today.");
        var item = existing ?? new Admission { CompanyId = tenant, LeadId = id, ApplicantId = r.ApplicantId, CourseId = lead.CourseId!.Value, IntakeId = r.IntakeId, CreatedBy = actor };
        var before = existing == null ? "null" : Json(existing);
        item.AgreedFeePaise = r.AgreedFeePaise;
        if (r.Confirm) { item.State = "Confirmed"; item.AdmissionDate = r.AdmissionDate; item.ConfirmedBy = actor; item.ConfirmedOn = DateTime.UtcNow; }
        if (existing == null) db.Admissions.Add(item); else item.Version++;
        item.UpdatedOn = DateTime.UtcNow; item.UpdatedBy = actor;
        EducationTransition.Apply(db, lead, r.Confirm ? "Admitted" : "Admission pending", actor);
        return ((object)item, new EducationEvent { EntityId = item.Id, Version = item.Version, Kind = "Admission", Description = "Admission " + item.State + " · payment independent", BeforeJson = before, AfterJson = Json(item) });
    }, ct);
}
