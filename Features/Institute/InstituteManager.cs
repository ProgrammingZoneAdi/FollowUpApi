using System.Data;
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

namespace FollowUpApi.Features.Institute;

public sealed record SetupWrite(long Version, string TimeZone, bool ImportNotNeeded, Guid? TestEnquiryId);
public sealed record HandoverWrite(Guid RequestKey, string PreviewHash, Guid? ReplacementUserId);
public sealed class InstituteManager(AppDbContext db, ICompanyAccessService access, IConfiguration config)
{
    private static void Require(bool ok, string message, int status = 400) { if (!ok) throw new WorkspaceException(status, message); }
    private async Task<string> Permit(Guid tenant, Guid actor, CancellationToken ct)
    {
        var a = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin"], ct);
        Require(a.Status == CompanyAccessStatus.Granted, "Owner/admin access required.", 403); return a.Role!;
    }
    public async Task<object> Memberships(Guid actor, CancellationToken ct)
        => await (from m in db.LinkCompanyUsers.AsNoTracking() join c in db.Companies on m.CompanyId equals c.Id join u in db.AppUsers on m.UserId equals u.Id
            where m.UserId == actor && !m.IsDeleted && m.Status == "Active" && !c.IsDeleted && c.Status == "Active" && !u.IsDeleted && u.Status == "Active"
            select new { company_id = c.Id, company_name = c.CompanyName, role = m.Role }).ToListAsync(ct);

    public async Task<object> Checklist(Guid tenant, Guid actor, CancellationToken ct)
    {
        await Permit(tenant, actor, ct); var c = await db.Companies.AsNoTracking().SingleAsync(x => x.Id == tenant, ct);
        var test = c.SetupEnquiryId.HasValue && await db.Leads.AnyAsync(x => x.CompanyId == tenant && x.Id == c.SetupEnquiryId && !x.IsDeleted, ct)
            && await db.LeadFollowUps.AnyAsync(x => x.CompanyId == tenant && x.LeadId == c.SetupEnquiryId && !x.IsDeleted, ct);
        var wa = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant, ct);
        var rows = new List<object>();
        void Step(string key, string title, bool done, bool optional, string route, string help) => rows.Add(new { key, title, state = done ? "Completed" : optional ? "Optional" : "Required", route, help });
        Step("profile", "Institute profile & timezone", !string.IsNullOrWhiteSpace(c.CompanyName) && !string.IsNullOrWhiteSpace(c.Email) && c.TimeZone != null, false, "/settings", "Review institute contact details in Settings. Save the explicit institute timezone below; UTC appointments are not shifted.");
        Step("staff", "Invite staff", await db.LinkCompanyUsers.AnyAsync(x => x.CompanyId == tenant && x.UserId != actor && !x.IsDeleted && x.Status == "Active", ct), true, "/team", "Invite staff with single-use links. A pending invitation is not an active membership; solo owners can continue without staff.");
        Step("courses", "Create a course and intake", await db.CourseIntakes.AnyAsync(x => x.CompanyId == tenant && !x.IsDeleted && x.State == "Active", ct), false, "/intakes", "Create a course first, then its active intake. Closed intakes remain historical.");
        Step("import", "Import existing enquiries", c.ImportNotNeeded || await db.ImportRows.AnyAsync(x => x.CompanyId == tenant && x.LeadId != null && (x.Status == "Imported" || x.Status == "Linked"), ct), true, "/data", "Review mappings and row results before importing. If you have no spreadsheet, explicitly mark import not needed below.");
        Step("source", "Create your first lead source", await db.LeadSources.AnyAsync(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active", ct), false, "/sources", "For example: walk-in, referral or website. Source labels alone do not activate an ad integration.");
        Step("reminders", "Review reminder hours", await db.ReminderSettings.AnyAsync(x => x.CompanyId == tenant, ct), false, "/notifications", "Save working hours and escalation preferences. In-app tasks remain available even when browser push is unavailable.");
        Step("whatsapp", "Optional official WhatsApp", wa?.Enabled == true && wa.SyncedAt > DateTime.UtcNow.AddHours(-24), true, "/whatsapp", "Connection/template sync is setup evidence, not proof of live delivery. Missing WhatsApp does not block enquiries or manual follow-ups.");
        Step("payments", "Student payments", await db.FeeAccounts.AnyAsync(x => x.CompanyId == tenant, ct), true, "/leads", "Open an enquiry → Demos & admission → pending fee commitment → Payments. Manual collections work separately from optional Razorpay sandbox setup. Never treat sandbox receipts as real money.");
        Step("test", "First real enquiry & action", test, false, "/leads", "Create an enquiry, then record its first outcome/next action. Select its ID below to verify this checkpoint. This is real institute data, not an automatically inserted demo.");
        return new { version = c.SetupVersion, timeZone = InstituteTime.Window(tenant, config, DateTime.UtcNow, db).Zone, c.ImportNotNeeded, testEnquiryId = c.SetupEnquiryId, steps = rows,
            health = new { pendingSignals = await db.ReminderSignals.CountAsync(x => x.CompanyId == tenant && x.ProcessedOn == null, ct), failedJobs = await db.ReminderJobs.CountAsync(x => x.CompanyId == tenant && x.State == "Failed", ct), unknownMessages = await db.WhatsAppMessages.CountAsync(x => x.CompanyId == tenant && x.State == "Unknown", ct), failedPayments = await db.PaymentInbox.CountAsync(x => x.CompanyId == tenant && (x.State == "Failed" || x.State == "Review"), ct), whatsapp = wa?.Health ?? "Not configured; core work remains available", workerStatus = "Queue counts only; no worker heartbeat or live delivery guarantee" },
            enquiries = await db.Leads.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted).OrderByDescending(x => x.CreatedOn).Take(100).Select(x => new { x.Id, name = x.LeadName }).ToListAsync(ct) };
    }
    public async Task<object> Save(Guid tenant, Guid actor, SetupWrite r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await new ApplicantCompatibility(db, config).LockAsync(tenant, ct); await Permit(tenant, actor, ct);
        var c = await db.Companies.SingleAsync(x => x.Id == tenant, ct); Require(c.SetupVersion == r.Version, "Setup changed. Refresh before saving.", 409);
        Require(!string.IsNullOrWhiteSpace(r.TimeZone), "Choose a valid timezone, for example Asia/Kolkata.");
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(r.TimeZone); } catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException) { throw new WorkspaceException(400, "Choose a valid timezone, for example Asia/Kolkata."); }
        if (r.TestEnquiryId.HasValue) Require(await db.Leads.AnyAsync(x => x.CompanyId == tenant && x.Id == r.TestEnquiryId && !x.IsDeleted, ct), "Enquiry not found in this institute.", 404);
        c.TimeZone = r.TimeZone; c.ImportNotNeeded = r.ImportNotNeeded; c.SetupEnquiryId = r.TestEnquiryId; c.SetupVersion++; c.UpdatedOn = DateTime.UtcNow; c.UpdatedBy = actor;
        db.ReminderAudits.Add(new() { CompanyId = tenant, CreatedBy = actor, Action = "Institute setup", Detail = "Timezone " + c.TimeZone + "; import not needed=" + c.ImportNotNeeded + "; test enquiry=" + c.SetupEnquiryId });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { version = c.SetupVersion };
    }

    private async Task<(LinkCompanyUser Member, List<Lead> Leads, List<DemoBooking> Demos, List<ReminderJob> Jobs, List<WhatsAppConversation> Threads, string Hash)> Impact(Guid tenant, Guid actor, Guid target, CancellationToken ct)
    {
        await Permit(tenant, actor, ct); Require(target != actor, "You cannot deactivate your own membership.", 409);
        var member = await db.LinkCompanyUsers.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.UserId == target && !x.IsDeleted, ct) ?? throw new WorkspaceException(404, "Member not found.");
        Require(!member.IsPrimaryOwner && member.Role != "Owner", "Owner memberships cannot be deactivated here.", 409);
        var leads = await db.Leads.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.AssignedToUserId == target).OrderBy(x => x.Id).ToListAsync(ct);
        var demos = await db.DemoBookings.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.CounsellorId == target && x.Outcome == "Booked").OrderBy(x => x.Id).ToListAsync(ct);
        var jobs = await db.ReminderJobs.Where(x => x.CompanyId == tenant && x.RecipientId == target && x.ReadOn == null && x.State != "Cancelled").OrderBy(x => x.Id).ToListAsync(ct);
        var threads = await db.WhatsAppConversations.Where(x => x.CompanyId == tenant && x.OwnerId == target).OrderBy(x => x.Id).ToListAsync(ct);
        var hash = AccountSecurity.Hash(JsonSerializer.Serialize(new { member.Id, member.Status, member.Role, member.UpdatedOn,
            leads = leads.Select(x => new { x.Id, x.UpdatedOn, x.ReminderVersion }), demos = demos.Select(x => new { x.Id, x.Version }), jobs = jobs.Select(x => new { x.Id, x.Version, x.State }), threads = threads.Select(x => new { x.Id, x.Version }) }));
        return (member, leads, demos, jobs, threads, hash);
    }
    public async Task<object> Preview(Guid tenant, Guid actor, Guid target, CancellationToken ct)
    {
        var impact = await Impact(tenant, actor, target, ct);
        return new { previewHash = impact.Hash, memberStatus = impact.Member.Status, open = impact.Leads.Count(x => x.Status is not ("Won" or "Lost")), allAssigned = impact.Leads.Count,
            bookedDemos = impact.Demos.Count, unreadTasks = impact.Jobs.Count, inboxThreads = impact.Threads.Count,
            leads = impact.Leads.Select(x => new { x.Id, x.LeadName, x.Status, x.NextFollowUpDate }),
            replacements = await (from m in db.LinkCompanyUsers join u in db.AppUsers on m.UserId equals u.Id where m.CompanyId == tenant && m.UserId != target && !m.IsDeleted && m.Status == "Active" && !u.IsDeleted && u.Status == "Active" select new { id = u.Id, u.Name }).ToListAsync(ct),
            explanation = "All assigned enquiries (including closed financial context) transfer. Unassigned enquiries become visible to managers; booked demos and unread tasks are assigned to you when no replacement is selected. Inbox threads return to manager triage—not automatically to the replacement. Old notification delivery attempts are cancelled. History and other institute memberships are retained." };
    }
    public async Task<object> Handover(Guid tenant, Guid actor, Guid target, HandoverWrite r, CancellationToken ct)
    {
        Require(r.RequestKey != Guid.Empty, "Request identity required.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct); await new ApplicantCompatibility(db, config).LockAsync(tenant, ct); await Permit(tenant, actor, ct);
        var previous = await db.StaffHandovers.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.RequestKey == r.RequestKey, ct);
        if (previous != null) { Require(previous.FromUserId == target && previous.ToUserId == r.ReplacementUserId && previous.PreviewHash == r.PreviewHash, "Request key reused with different handover.", 409); return previous; }
        var impact = await Impact(tenant, actor, target, ct);
        Require(impact.Member.Status == "Active" && impact.Hash == r.PreviewHash, "Work or membership changed. Refresh the handover preview.", 409);
        var recipient = r.ReplacementUserId ?? actor;
        Require(recipient != target && await db.LinkCompanyUsers.AnyAsync(x => x.CompanyId == tenant && x.UserId == recipient && !x.IsDeleted && x.Status == "Active" && x.User != null && !x.User.IsDeleted && x.User.Status == "Active", ct), "Replacement must be an active member of this institute.");
        var transferredIds = impact.Demos.Select(x => x.Id).ToHashSet();
        var resulting = await db.DemoBookings.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Outcome != "Cancelled").ToListAsync(ct);
        foreach (var item in resulting.Where(x => transferredIds.Contains(x.Id))) item.CounsellorId = recipient;
        var capacities = await db.CourseIntakes.Where(x => x.CompanyId == tenant).ToDictionaryAsync(x => x.Id, x => x.DemoCapacity, ct);
        foreach (var item in resulting.Where(x => transferredIds.Contains(x.Id)))
            Education.DemoSchedulePolicy.Validate(item, resulting, capacities.GetValueOrDefault(item.IntakeId, 1));
        foreach (var demo in impact.Demos)
        {
            demo.CounsellorId = recipient; demo.Version++; demo.UpdatedOn = DateTime.UtcNow; demo.UpdatedBy = actor;
            db.EducationEvents.Add(new() { CompanyId = tenant, LeadId = demo.LeadId, EntityId = demo.Id, Version = demo.Version, Kind = "Demo", Description = "Staff handover; counsellor changed; schedule retained", CreatedBy = actor, RequestKey = Guid.NewGuid() });
        }
        foreach (var lead in impact.Leads)
        {
            lead.AssignedToUserId = r.ReplacementUserId; lead.UpdatedOn = DateTime.UtcNow; lead.UpdatedBy = actor;
            db.LeadAssignmentEvents.Add(new() { CompanyId = tenant, LeadId = lead.Id, PreviousUserId = target, AssignedUserId = r.ReplacementUserId, CreatedBy = actor, Description = "Staff deactivation handover" });
        }
        foreach (var job in impact.Jobs)
        {
            job.RecipientId = job.SourceKind == "Payment" && !await access.HasCapabilityAsync(tenant, recipient, "finance.collect", ct) ? actor : recipient;
            job.Version++; job.Generation++; job.LeaseId = null; job.LeaseUntil = null;
            job.State = job.SourceKind is "Sales" or "Demo" or "Capture" ? "Cancelled" : "Pending";
            job.Result = "Staff handover; obsolete sales/demo versions cancelled; replacement work remains in manager queues and new outbox generations";
            foreach (var attempt in await db.ReminderPushAttempts.Where(x => x.CompanyId == tenant && x.JobId == job.Id && x.State != "Displayed" && x.State != "Cancelled").ToListAsync(ct)) { attempt.State = "Cancelled"; attempt.Result = "Staff handover; previous recipient revoked"; }
        }
        foreach (var thread in impact.Threads) { thread.OwnerId = null; thread.Version++; db.WhatsAppEvents.Add(new() { CompanyId = tenant, ConversationId = thread.Id, CreatedBy = actor, Kind = "Handoff/note", EventKey = Guid.NewGuid().ToString("N"), Detail = "Staff deactivated; returned to manager triage. No shared thread access granted to replacement." }); }
        foreach (var subscription in await db.BrowserPushSubscriptions.Where(x => x.CompanyId == tenant && x.UserId == target && x.Active).ToListAsync(ct)) subscription.Active = false;
        impact.Member.Status = "Inactive"; impact.Member.UpdatedOn = DateTime.UtcNow; impact.Member.UpdatedBy = actor;
        var audit = new StaffHandover { CompanyId = tenant, CreatedBy = actor, RequestKey = r.RequestKey, FromUserId = target, ToUserId = r.ReplacementUserId, PreviewHash = r.PreviewHash,
            Detail = $"Enquiries: {impact.Leads.Count}; booked demos: {impact.Demos.Count}; unread tasks: {impact.Jobs.Count}; inbox triage: {impact.Threads.Count}; fallback task/demo manager: {actor}" };
        db.Add(audit); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return audit;
    }
}
