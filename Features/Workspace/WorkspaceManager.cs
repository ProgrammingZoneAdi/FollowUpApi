using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.FollowUps;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Workspace;

public sealed record OutcomeRequest(Guid RequestKey, DateTimeOffset ExpectedUpdatedOn, string Outcome, string Channel, string Note, DateTimeOffset? NextAction);
public sealed class WorkspaceException(int status, string message) : Exception(message) { public int Status { get; } = status; }
public sealed class TimelineItem
{
    public Guid Id { get; set; }
    public DateTime At { get; set; }
    public Guid? ActorId { get; set; }
    public string Kind { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Text { get; set; } = "";
}

public sealed class WorkspaceManager(AppDbContext db, ICompanyAccessService access, IFollowUpManager followups, IConfiguration config)
{
    public static readonly string[] Queues = ["new", "due-now", "late-today", "overdue", "needs-scheduling", "unassigned"];
    public static readonly string[] Outcomes = ["No answer", "Busy", "Wrong number", "Connected", "Interested", "Won", "Lost"];
    private async Task<(IQueryable<Lead> Query, bool Manager)> Visible(Guid tenant, Guid actor, CancellationToken ct)
    {
        var membership = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin", "Counsellor", "Staff"], ct);
        if (membership.Status != CompanyAccessStatus.Granted) throw new WorkspaceException(403, "Workspace access denied.");
        var manager = ApplicantCompatibility.Manager(membership.Role);
        return (db.Leads.Where(x => x.CompanyId == tenant && !x.IsDeleted && (manager || x.AssignedToUserId == actor)), manager);
    }
    public static IQueryable<Lead> Queue(IQueryable<Lead> query, string queue, DateTime now, DateTime start, DateTime end)
    {
        var open = query.Where(x => x.Status != "Won" && x.Status != "Lost");
        var soon = now.AddMinutes(15);
        return queue switch
        {
            "new" => open.Where(x => x.Status == "New"),
            "due-now" => open.Where(x => x.NextFollowUpDate >= now && x.NextFollowUpDate <= soon && x.NextFollowUpDate < end),
            "late-today" => open.Where(x => x.NextFollowUpDate >= start && x.NextFollowUpDate < now),
            "overdue" => open.Where(x => x.NextFollowUpDate < start),
            "needs-scheduling" => open.Where(x => x.NextFollowUpDate == null),
            "unassigned" => open.Where(x => x.AssignedToUserId == null),
            _ => throw new WorkspaceException(400, "Choose a valid workspace queue.")
        };
    }
    public async Task<object> Today(Guid tenant, Guid actor, string queue, int page, string? search, CancellationToken ct)
    {
        if (page < 1 || page > 100000 || (search?.Length ?? 0) > 150) throw new WorkspaceException(400, "Invalid page or search (maximum 150 characters).");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        var (visible, manager) = await Visible(tenant, actor, ct);
        if (queue == "unassigned" && !manager) throw new WorkspaceException(403, "Only managers can view unassigned work.");
        var now = DateTime.UtcNow; var day = InstituteTime.Window(tenant, config, now, db);
        if (!string.IsNullOrWhiteSpace(search)) { search = search.Trim(); visible = visible.Where(x => x.LeadName.Contains(search) || x.Mobile.Contains(search)); }
        var counts = new Dictionary<string, int>();
        foreach (var name in Queues.Where(x => x != "unassigned" || manager)) counts[name] = await Queue(visible, name, now, day.Start, day.End).CountAsync(ct);
        var rows = await Queue(visible, queue, now, day.Start, day.End).AsNoTracking()
            .OrderBy(x => x.NextFollowUpDate).ThenBy(x => x.CreatedOn).ThenBy(x => x.Id).Skip((page - 1) * 20).Take(20)
            .Select(x => new { id = x.Id, name = x.LeadName, phone = x.ContactPoint != null ? x.ContactPoint.CanonicalValue : null,
                course = x.Course != null ? x.Course.CourseName : null, owner = x.AssignedToUser != null ? x.AssignedToUser.Name : null,
                status = x.Status, next = x.NextFollowUpDate, version = x.UpdatedOn ?? x.CreatedOn,
                latestNote = db.LeadFollowUps.Where(f => f.CompanyId == tenant && f.LeadId == x.Id && !f.IsDeleted).OrderByDescending(f => f.FollowUpDate).ThenByDescending(f => f.Id).Select(f => f.Remark).FirstOrDefault() }).ToListAsync(ct);
        await tx.CommitAsync(ct);
        return new { rows, counts, page, pageSize = 20, queue, time_zone = day.Zone, generatedAt = now };
    }
    public async Task<object> Record(Guid tenant, Guid actor, Guid leadId, OutcomeRequest input, CancellationToken ct)
    {
        if (input.RequestKey == Guid.Empty || !Outcomes.Contains(input.Outcome) || !new[] { "Call", "WhatsApp", "Email", "Meeting", "Other" }.Contains(input.Channel)) throw new WorkspaceException(400, "Choose an outcome and channel; a retry key is required.");
        if (string.IsNullOrWhiteSpace(input.Note) || input.Note.Length > 2000) throw new WorkspaceException(400, "Add a note (maximum 2,000 characters).");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(input))));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
        var (visible, _) = await Visible(tenant, actor, ct);
        var lead = await visible.SingleOrDefaultAsync(x => x.Id == leadId, ct) ?? throw new WorkspaceException(404, "Enquiry not found.");
        var prior = await db.LeadFollowUps.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.RequestKey == input.RequestKey, ct);
        if (prior != null)
        {
            if (prior.LeadId != leadId || prior.CreatedBy != actor || prior.RequestHash != hash) throw new WorkspaceException(409, "Retry key was used for different data. Reload before starting another interaction.");
            return new { interactionId = prior.Id, replayed = true };
        }
        if (!LeadSchedule.VersionMatches(input.ExpectedUpdatedOn.UtcDateTime, lead.UpdatedOn ?? lead.CreatedOn)) throw new WorkspaceException(409, "Enquiry changed. Your draft is preserved; reload its version and review before saving.");
        var status = input.Outcome switch { "Connected" => "Contacted", "Interested" => "Follow-up", "Won" => "Won", "Lost" => "Lost", _ => lead.Status };
        if (status is not ("Won" or "Lost") && (!input.NextAction.HasValue || input.NextAction.Value <= DateTimeOffset.UtcNow)) throw new WorkspaceException(400, "Choose a future next action for this open enquiry.");
        var result = await followups.AddFollowUpAsync(tenant, leadId, actor, new AddFollowUpRequest
        {
            ExpectedUpdatedOn = input.ExpectedUpdatedOn, FollowUpType = input.Channel, Remark = input.Note.Trim(),
            StatusAfterFollowUp = status, NextFollowUpDate = input.NextAction, LostReason = status == "Lost" ? input.Note.Trim() : null
        }, ct);
        if (!result.Success) throw new WorkspaceException(result.Status == ServiceResultStatus.Conflict ? 409 : result.Status == ServiceResultStatus.Forbidden ? 403 : 400, result.Message);
        var interaction = await db.LeadFollowUps.SingleAsync(x => x.Id == result.Data!.FollowUpId && x.CompanyId == tenant, ct);
        interaction.RequestKey = input.RequestKey; interaction.RequestHash = hash; interaction.Outcome = input.Outcome;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new { interactionId = interaction.Id, replayed = false };
    }
    public async Task<object> Timeline(Guid tenant, Guid actor, Guid leadId, int page, DateTimeOffset? before, CancellationToken ct)
    {
        if (page < 1 || page > 100000) throw new WorkspaceException(400, "Invalid timeline page.");
        var (visible, _) = await Visible(tenant, actor, ct);
        if (!await visible.AnyAsync(x => x.Id == leadId, ct)) throw new WorkspaceException(404, "Enquiry not found.");
        var until = before?.UtcDateTime ?? DateTime.UtcNow;
        var interactions = db.LeadFollowUps.Where(x => x.CompanyId == tenant && x.LeadId == leadId && !x.IsDeleted && x.CreatedOn <= until)
            .Select(x => new TimelineItem { Id = x.Id, At = x.CreatedOn, ActorId = x.CreatedBy, Kind = "Interaction", Origin = x.Outcome == null ? "Manual / legacy entry" : "Manual outcome — not provider verified", Text = x.FollowUpType + ": " + (x.Outcome ?? "Outcome not recorded") + " — " + x.Remark });
        var statuses = db.LeadStatusHistories.Where(x => x.CompanyId == tenant && x.LeadId == leadId && !x.IsDeleted && x.CreatedOn <= until)
            .Select(x => new TimelineItem { Id = x.Id, At = x.CreatedOn, ActorId = x.CreatedBy, Kind = "Status", Origin = "Application status history", Text = x.OldStatus + " → " + x.NewStatus + ": " + x.Remarks });
        var assignments = db.LeadAssignmentEvents.Where(x => x.CompanyId == tenant && x.LeadId == leadId && !x.IsDeleted && x.CreatedOn <= until)
            .Select(x => new TimelineItem { Id = x.Id, At = x.CreatedOn, ActorId = x.CreatedBy, Kind = "Assignment", Origin = x.Description.StartsWith("Public form capture:") ? "Public form / automatic assignment" : "Manual assignment", Text = x.Description });
        var education = db.EducationEvents.Where(x => x.CompanyId == tenant && x.LeadId == leadId && x.CreatedOn <= until)
            .Select(x => new TimelineItem { Id = x.Id, At = x.CreatedOn, ActorId = x.CreatedBy, Kind = x.Kind, Origin = x.Kind == "Finance" ? "Finance ledger — evidence in description" : "Manual education event", Text = x.Description });
        var query = interactions.Concat(statuses).Concat(assignments).Concat(education);
        var count = await query.CountAsync(ct);
        var events = await query.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct);
        var actors = events.Select(x => x.ActorId).ToArray();
        var names = await db.AppUsers.Where(x => actors.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        return new { page, total = count, before = until, time_zone = InstituteTime.Window(tenant, config, DateTime.UtcNow, db).Zone,
            rows = events.Select(x => new { x.Id, x.At, x.Kind, x.Origin, x.Text, actor = x.ActorId.HasValue ? names.GetValueOrDefault(x.ActorId.Value, "Former user") : "Not recorded" }) };
    }
    public async Task<object> Contact(Guid tenant, Guid actor, Guid leadId, CancellationToken ct)
    {
        var (visible, _) = await Visible(tenant, actor, ct);
        return await visible.AsNoTracking().Where(x => x.Id == leadId)
            .Select(x => new { name = x.LeadName, phone = x.ContactPoint != null ? x.ContactPoint.CanonicalValue : null })
            .SingleOrDefaultAsync(ct) ?? throw new WorkspaceException(404, "Enquiry not found.");
    }
}
