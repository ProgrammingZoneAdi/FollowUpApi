using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Reminders;

public record ReminderActionRequest(long Version, DateTimeOffset? Until);
public record ReminderSettingsRequest(long Version, int StartHour, int EndHour, int DaysMask, int DemoLeadMinutes, int EscalateAfterMinutes, bool EscalationsEnabled);
public record SubscribeRequest(string Endpoint, string P256dh, string Auth);
public record PushReceiptRequest(string Receipt, bool Displayed = false);

public sealed class ReminderManager(AppDbContext db, ICompanyAccessService access, ReminderEngine engine,
    IConfiguration config, IPushTransport push, ReminderWorkerHealth health)
{
    private async Task<bool> Access(Guid tenant, Guid actor, bool admin, CancellationToken ct)
    {
        var check = await access.CheckAccessAsync(tenant, actor, admin ? ["Owner", "Admin"] : ["Owner", "Admin", "Counsellor", "Staff"], ct);
        if (check.Status != CompanyAccessStatus.Granted) throw new WorkspaceException(403, "Notification access denied.");
        return check.Role is "Owner" or "Admin";
    }
    public async Task<object> List(Guid tenant, Guid actor, int page, CancellationToken ct)
    {
        var manager = await Access(tenant, actor, false, ct);
        if (page is < 1 or > 100000) throw new WorkspaceException(400, "Choose a valid notification page.");
        var visibleLeads = db.Leads.Where(x => x.CompanyId == tenant && !x.IsDeleted && (manager || x.AssignedToUserId == actor));
        var q = db.ReminderJobs.AsNoTracking().Where(x => x.CompanyId == tenant && x.RecipientId == actor && (x.SourceKind == "Sales" || x.SourceKind == "Demo" || x.SourceKind == "Capture" || x.SourceKind == "Payment" && manager) && visibleLeads.Any(l => l.Id == x.LeadId));
        var rows = await q.OrderByDescending(x => x.CreatedOn).ThenBy(x => x.Id).Skip((page - 1) * 20).Take(20)
            .Select(x => new { x.Id, x.LeadId, student = visibleLeads.Where(l => l.Id == x.LeadId).Select(l => l.LeadName).First(),
                x.SourceKind, x.Purpose, x.SourceVersion, x.DueAt, x.State, x.Result, x.Version, x.DeliveredOn, x.ReadOn, x.Generation,
                push = db.ReminderPushAttempts.Where(p => p.CompanyId == tenant && p.JobId == x.Id && p.Generation == x.Generation).Select(p => new { p.State, p.Result }).ToList() }).ToListAsync(ct);
        // The unread count rechecks source versions even before outbox processing catches up.
        var unread = await q.CountAsync(x => x.State == "Delivered" && x.ReadOn == null &&
            ((x.SourceKind == "Sales" || x.SourceKind == "Capture") && db.Leads.Any(l => l.CompanyId == tenant && l.Id == x.SourceId && l.ReminderVersion == x.SourceVersion && l.Status != "Won" && l.Status != "Lost")
            || x.SourceKind == "Demo" && db.DemoBookings.Any(d => d.CompanyId == tenant && d.Id == x.SourceId && d.Version == x.SourceVersion && d.Outcome == "Booked")), ct);
        foreach (var feeJob in await q.Where(x => x.SourceKind == "Payment" && x.State == "Delivered" && x.ReadOn == null).ToListAsync(ct))
            if (await engine.Eligible(feeJob, ct)) unread++;
        return new { rows, unread, total = await q.CountAsync(ct), page, time_zone = engine.Zone(tenant) };
    }
    public async Task<object> Status(Guid tenant, Guid actor, CancellationToken ct)
    {
        var manager = await Access(tenant, actor, false, ct);
        return new { manager, settings = await engine.Settings(tenant, ct), time_zone = engine.Zone(tenant), workerEnabled = config.GetValue("Reminders:WorkerEnabled", true),
            health.LastCycleUtc, health.Error, pushReady = push.Ready, publicKey = push.Ready ? push.PublicKey : "", setup = push.SetupMessage,
            subscriptions = await db.BrowserPushSubscriptions.CountAsync(x => x.CompanyId == tenant && x.UserId == actor && x.Active, ct) };
    }
    public async Task<object> SaveSettings(Guid tenant, Guid actor, ReminderSettingsRequest r, CancellationToken ct)
    {
        await Access(tenant, actor, true, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
        var stored = await db.ReminderSettings.SingleOrDefaultAsync(x => x.CompanyId == tenant, ct);
        if (stored != null && stored.Version != r.Version || stored == null && r.Version != 1) throw new WorkspaceException(409, "Preferences changed. Refresh and review.");
        var s = stored ?? new ReminderSettings { CompanyId = tenant, CreatedBy = actor };
        var before = JsonSerializer.Serialize(s);
        s.StartHour = r.StartHour; s.EndHour = r.EndHour; s.DaysMask = r.DaysMask; s.DemoLeadMinutes = r.DemoLeadMinutes;
        s.EscalateAfterMinutes = r.EscalateAfterMinutes; s.EscalationsEnabled = r.EscalationsEnabled;
        var error = ReminderRules.Validate(s); if (error != null) throw new WorkspaceException(400, error);
        s.Version++; s.UpdatedBy = actor; s.UpdatedOn = engine.Now;
        if (stored == null) db.ReminderSettings.Add(s);
        // Wake queued work to re-evaluate new preferences, without changing source deadlines.
        foreach (var job in await db.ReminderJobs.Where(x => x.CompanyId == tenant && x.State == "Pending" && (x.SourceKind == "Sales" || x.SourceKind == "Demo" || x.SourceKind == "Capture")).ToListAsync(ct)) { job.DueAt = engine.Now; job.Version++; }
        db.ReminderAudits.Add(new ReminderAudit { CompanyId = tenant, CreatedBy = actor, Action = "Preferences", Detail = before + " -> " + JsonSerializer.Serialize(s) });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { s.Version };
    }
    public async Task<object> Act(Guid tenant, Guid actor, Guid id, string action, ReminderActionRequest r, CancellationToken ct)
    {
        await Access(tenant, actor, false, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = (await db.ReminderJobs.FromSqlInterpolated($"SELECT * FROM \"ReminderJobs\" WHERE \"CompanyId\"={tenant} AND \"Id\"={id} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
        if (job == null || job.RecipientId != actor || !await engine.CanRead(tenant, actor, job.LeadId, ct)) throw new WorkspaceException(404, "Notification not found.");
        if (action == "read" && job.ReadOn.HasValue) return new { job.Version };
        if (action == "snooze" && r.Until.HasValue && job.SnoozedUntil.HasValue && LeadSchedule.VersionMatches(r.Until.Value.UtcDateTime, job.SnoozedUntil.Value)) return new { job.Version };
        if (job.Version != r.Version || job.State == "Leased") throw new WorkspaceException(409, "Notification changed. Refresh before acting.");
        if (action == "read") job.ReadOn = engine.Now;
        else if (action == "snooze")
        {
            if (!await engine.Eligible(job, ct)) throw new WorkspaceException(409, "This reminder is obsolete. Open the current enquiry instead.");
            if (!r.Until.HasValue || r.Until <= engine.Now || r.Until > engine.Now.AddDays(7)) throw new WorkspaceException(400, "Snooze must be in the future, within seven days.");
            job.SnoozedUntil = r.Until.Value.UtcDateTime; job.Generation++; job.State = "Pending"; job.Attempts = 0;
            job.DueAt = await engine.EffectiveDue(job, ct); job.Result = "Snoozed; the enquiry's next action was not changed.";
        }
        else throw new WorkspaceException(400, "Choose read or snooze.");
        job.Version++; job.UpdatedBy = actor; job.UpdatedOn = engine.Now;
        db.ReminderAudits.Add(new ReminderAudit { CompanyId = tenant, JobId = id, CreatedBy = actor, Action = action, Detail = r.Until?.ToString("O") ?? "Read" });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { job.Version, job.DueAt };
    }
    public async Task<object> Subscribe(Guid tenant, Guid actor, SubscribeRequest r, CancellationToken ct)
    {
        await Access(tenant, actor, false, ct);
        if (!push.Ready) throw new WorkspaceException(400, push.SetupMessage);
        if (r.Endpoint == null || !WebPushTransport.AllowedEndpoint(r.Endpoint, config) || WebPushTransport.Decode(r.P256dh).Length != 65 || WebPushTransport.Decode(r.Auth).Length != 16)
            throw new WorkspaceException(400, "Invalid or unsupported browser subscription. No request was sent to its endpoint.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
        var hash = WebPushTransport.Hash(r.Endpoint);
        var sub = await db.BrowserPushSubscriptions.SingleOrDefaultAsync(x => x.EndpointHash == hash, ct);
        if (sub != null && sub.UserId != actor) throw new WorkspaceException(409, "This browser subscription belongs to another account. Disable browser push and enable it again for this account.");
        if (sub == null && await db.BrowserPushSubscriptions.CountAsync(x => x.CompanyId == tenant && x.UserId == actor && x.Active, ct) >= 5)
            throw new WorkspaceException(400, "Five active browsers already registered. Disable existing subscriptions first.");
        var user = await db.AppUsers.SingleAsync(x => x.Id == actor, ct);
        sub ??= new BrowserPushSubscription { UserId = actor, EndpointHash = hash, CreatedBy = actor };
        if (db.Entry(sub).State == EntityState.Detached) db.BrowserPushSubscriptions.Add(sub);
        sub.CompanyId = tenant; sub.Active = true; sub.SecurityVersion = user.SecurityVersion; sub.UpdatedOn = engine.Now;
        sub.ProtectedJson = engine.Protector.Protect(JsonSerializer.Serialize(new BrowserSubscription(r.Endpoint, r.P256dh, r.Auth)));
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { subscribed = true };
    }
    public async Task<object> Disable(Guid tenant, Guid actor, CancellationToken ct)
    {
        await Access(tenant, actor, false, ct);
        foreach (var s in await db.BrowserPushSubscriptions.Where(x => x.CompanyId == tenant && x.UserId == actor && x.Active).ToListAsync(ct)) s.Active = false;
        await db.SaveChangesAsync(ct); return new { disabled = true, message = "Browser push disabled for this account/institute. In-app reminders remain." };
    }
    public async Task<object?> Receipt(PushReceiptRequest r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Receipt) || r.Receipt.Length > 100) return null;
        var hash = WebPushTransport.Hash(r.Receipt);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var attempt = (await db.ReminderPushAttempts.FromSqlInterpolated($"SELECT * FROM \"ReminderPushAttempts\" WHERE \"ReceiptHash\"={hash} FOR UPDATE").ToListAsync(ct)).SingleOrDefault();
        if (attempt == null || attempt.State is not ("Dispatching" or "Accepted" or "Unknown" or "Displayed") || !await engine.PushEligible(attempt, ct)) return null;
        if (r.Displayed)
        {
            attempt.State = "Displayed"; attempt.DisplayedOn ??= engine.Now; attempt.Result = "Browser reported notification display; not proof the user read it.";
            attempt.LeaseId = null; attempt.LeaseUntil = null;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        return new { title = "FollowUp reminder", body = "You have a current work reminder. Open your notification centre.", tag = attempt.JobId.ToString() + ":" + attempt.Generation, route = "#/notifications" };
    }
}
