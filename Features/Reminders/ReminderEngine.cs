using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Reminders;

public sealed class ReminderEngine(AppDbContext db, ICompanyAccessService access, IConfiguration config,
    TimeProvider clock, IDataProtectionProvider protection, IPushTransport push)
{
    public DateTime Now => clock.GetUtcNow().UtcDateTime;
    public IDataProtector Protector => protection.CreateProtector("FollowUp.Reminders.v1");
    public string Zone(Guid tenant) => InstituteTime.Window(tenant, config, Now, db).Zone;
    public async Task<ReminderSettings> Settings(Guid tenant, CancellationToken ct) =>
        await db.ReminderSettings.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant, ct) ?? new ReminderSettings { CompanyId = tenant };

    public async Task<bool> CanRead(Guid tenant, Guid actor, Guid leadId, CancellationToken ct)
    {
        var a = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin", "Counsellor", "Staff"], ct);
        if (a.Status != CompanyAccessStatus.Granted) return false;
        var manager = a.Role is "Owner" or "Admin";
        return await db.Leads.AsNoTracking().AnyAsync(x => x.CompanyId == tenant && x.Id == leadId && !x.IsDeleted && (manager || x.AssignedToUserId == actor), ct);
    }

    private async Task<(Guid Lead, Guid? Recipient, DateTime Due, long Version)?> Source(Guid tenant, string kind, Guid id, CancellationToken ct)
    {
        if (kind == "Payment")
        {
            var fee = await db.FeeAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id, ct);
            if (fee == null) return null;
            var entries = await db.FeeEntries.AsNoTracking().Where(x => x.CompanyId == tenant && x.FeeAccountId == id && x.Evidence != "Razorpay test").ToListAsync(ct);
            if (Finance.FinanceManager.Totals(fee, entries).Outstanding <= 0) return null;
            return (fee.LeadId, null, fee.DueAt ?? fee.CreatedOn, fee.Version);
        }
        if (kind == "Capture")
        {
            var lead = await db.Leads.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && !x.IsDeleted, ct);
            if (lead == null || lead.Status is "Won" or "Lost") return null;
            return (lead.Id, lead.AssignedToUserId, lead.CreatedOn, lead.ReminderVersion);
        }
        if (kind == "Sales")
        {
            var lead = await db.Leads.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && !x.IsDeleted, ct);
            if (lead?.NextFollowUpDate == null || lead.Status is "Won" or "Lost") return null;
            return (lead.Id, lead.AssignedToUserId, lead.NextFollowUpDate.Value, lead.ReminderVersion);
        }
        if (kind == "Demo")
        {
            var demo = await db.DemoBookings.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && !x.IsDeleted && x.Outcome == "Booked", ct);
            if (demo == null || !await db.Leads.AnyAsync(x => x.CompanyId == tenant && x.Id == demo.LeadId && !x.IsDeleted, ct)) return null;
            return (demo.LeadId, demo.CounsellorId, demo.StartsAt, demo.Version);
        }
        return null; // Payment purposes are not consumed or cancelled by this engine.
    }
    public async Task<bool> Eligible(ReminderJob job, CancellationToken ct)
    {
        if (job.SourceKind is not ("Sales" or "Demo" or "Capture" or "Payment")) return false;
        var source = await Source(job.CompanyId, job.SourceKind, job.SourceId, ct);
        if (source == null || job.SourceKind != "Payment" && source.Value.Version != job.SourceVersion || !await CanRead(job.CompanyId, job.RecipientId, job.LeadId, ct)) return false;
        if (job.SourceKind == "Payment") return await access.HasCapabilityAsync(job.CompanyId, job.RecipientId, "finance.collect", ct);
        if (job.SourceKind == "Capture")
            return source.Value.Recipient == job.RecipientId || source.Value.Recipient == null &&
                (await access.CheckAccessAsync(job.CompanyId, job.RecipientId, ["Owner"], ct)).Status == CompanyAccessStatus.Granted;
        if (job.Purpose == "Escalation")
        {
            var settings = await Settings(job.CompanyId, ct);
            return (await access.CheckAccessAsync(job.CompanyId, job.RecipientId, ["Owner"], ct)).Status == CompanyAccessStatus.Granted;
        }
        return source.Value.Recipient == job.RecipientId;
    }
    public async Task<DateTime> EffectiveDue(ReminderJob job, CancellationToken ct)
    {
        var source = await Source(job.CompanyId, job.SourceKind, job.SourceId, ct);
        if (source == null) return Now;
        var settings = await Settings(job.CompanyId, ct);
        if (job.Purpose == "Escalation" && !settings.EscalationsEnabled) return Now.AddDays(1);
        var due = job.Purpose == "Escalation" ? source.Value.Due.AddMinutes(settings.EscalateAfterMinutes)
            : job.SourceKind == "Demo" ? source.Value.Due.AddMinutes(-settings.DemoLeadMinutes) : source.Value.Due;
        if (job.SnoozedUntil > due) due = job.SnoozedUntil.Value;
        return ReminderRules.NextOpen(due > Now ? due : Now, Zone(job.CompanyId), settings);
    }

    public async Task<bool> ExpandOne(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var signal = (await db.ReminderSignals.FromSqlRaw("SELECT * FROM \"ReminderSignals\" WHERE \"ProcessedOn\" IS NULL ORDER BY \"CreatedOn\" FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct)).SingleOrDefault();
        if (signal == null) return false;
        await new Domain.Managers.ApplicantCompatibility(db, config).LockAsync(signal.CompanyId, ct);
        var source = await Source(signal.CompanyId, signal.SourceKind, signal.SourceId, ct);
        var activeVersion = source?.Version ?? -1;
        // Cancel only this feature's matching source, never future payment tasks.
        if (signal.SourceKind is "Sales" or "Demo")
        {
            var old = await db.ReminderJobs.Where(x => x.CompanyId == signal.CompanyId && x.SourceKind == signal.SourceKind && x.SourceId == signal.SourceId
                && x.State != "Cancelled" && x.SourceVersion != activeVersion).ToListAsync(ct);
            foreach (var job in old) { job.State = "Cancelled"; job.Result = "Superseded schedule or closed/cancelled source."; job.Version++; job.LeaseId = null; }
            if (source.HasValue)
            {
                var s = source.Value;
                var settings = await Settings(signal.CompanyId, ct);
                async Task Add(Guid recipient, string purpose)
                {
                    if (await db.ReminderJobs.AnyAsync(x => x.CompanyId == signal.CompanyId && x.SourceKind == signal.SourceKind && x.SourceId == signal.SourceId && x.SourceVersion == s.Version && x.Purpose == purpose && x.RecipientId == recipient, ct)) return;
                    var job = new ReminderJob { CompanyId = signal.CompanyId, LeadId = s.Lead, SourceKind = signal.SourceKind, SourceId = signal.SourceId,
                        SourceVersion = s.Version, RecipientId = recipient, Purpose = purpose };
                    job.DueAt = await EffectiveDue(job, ct); db.ReminderJobs.Add(job);
                }
                if (s.Recipient.HasValue) await Add(s.Recipient.Value, "Due");
                // Create dormant escalation jobs too; eligibility rechecks settings on execution.
                var owners = await db.LinkCompanyUsers.Where(x => x.CompanyId == signal.CompanyId && x.Role == "Owner" && !x.IsDeleted && x.Status == "Active").Select(x => x.UserId).Distinct().ToListAsync(ct);
                foreach (var owner in owners) await Add(owner, "Escalation");
            }
        }
        signal.ProcessedOn = Now;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear();
        return true;
    }

    public async Task<(Guid Id, Guid Lease)?> Claim(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = Now;
        var job = (await db.ReminderJobs.FromSqlInterpolated($"SELECT * FROM \"ReminderJobs\" WHERE \"SourceKind\" IN ('Sales','Demo','Capture','Payment') AND ((\"State\" = 'Pending' AND \"DueAt\" <= {now}) OR (\"State\" = 'Leased' AND \"LeaseUntil\" < {now})) ORDER BY \"DueAt\" FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct)).SingleOrDefault();
        if (job == null) return null;
        if (job.Attempts >= 5) { job.State = "Failed"; job.Result = "Worker retry limit reached; inspect the source and server health."; job.Version++; await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear(); return null; }
        job.LeaseId = Guid.NewGuid(); job.LeaseUntil = now.AddMinutes(2); job.State = "Leased"; job.Attempts++; job.Version++;
        var result = (job.Id, job.LeaseId.Value);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear();
        return result;
    }

    public async Task Deliver(Guid id, Guid lease, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = (await db.ReminderJobs.FromSqlInterpolated($"SELECT * FROM \"ReminderJobs\" WHERE \"Id\"={id} FOR UPDATE").ToListAsync(ct)).Single();
        if (job.LeaseId != lease || job.State != "Leased" || job.LeaseUntil < Now) return;
        if (!await Eligible(job, ct)) { job.State = "Cancelled"; job.Result = "Source, assignment or recipient is no longer eligible."; }
        else
        {
            var due = await EffectiveDue(job, ct);
            if (due > Now.AddSeconds(1)) { job.State = "Pending"; job.DueAt = due; job.Attempts = 0; job.Result = "Waiting for schedule or working hours."; }
            else
            {
                job.State = "Delivered"; job.DeliveredOn = Now; job.ReadOn = null; job.Result = "Available in notification centre.";
                var subscriptions = await db.BrowserPushSubscriptions.Where(x => x.CompanyId == job.CompanyId && x.UserId == job.RecipientId && x.Active).ToListAsync(ct);
                foreach (var subscription in subscriptions)
                {
                    if (await db.ReminderPushAttempts.AnyAsync(x => x.JobId == job.Id && x.SubscriptionId == subscription.Id && x.Generation == job.Generation, ct)) continue;
                    var token = WebPushTransport.Token();
                    db.ReminderPushAttempts.Add(new ReminderPushAttempt { CompanyId = job.CompanyId, JobId = job.Id, SubscriptionId = subscription.Id, Generation = job.Generation,
                        DueAt = Now, ReceiptHash = WebPushTransport.Hash(token), ProtectedReceipt = Protector.Protect(token), ReceiptExpiresOn = Now.AddHours(2) });
                }
                db.ReminderAudits.Add(new ReminderAudit { CompanyId = job.CompanyId, JobId = job.Id, Action = "In-app delivery", Detail = "Generation " + job.Generation });
            }
        }
        job.LeaseId = null; job.LeaseUntil = null; job.Version++;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear();
    }

    public async Task<bool> PushEligible(ReminderPushAttempt attempt, CancellationToken ct)
    {
        var job = await db.ReminderJobs.AsNoTracking().SingleAsync(x => x.Id == attempt.JobId && x.CompanyId == attempt.CompanyId, ct);
        var subscription = await db.BrowserPushSubscriptions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == attempt.SubscriptionId && x.CompanyId == attempt.CompanyId && x.UserId == job.RecipientId && x.Active, ct);
        return subscription != null && attempt.ReceiptExpiresOn > Now && job.State == "Delivered" && job.Generation == attempt.Generation
            && await db.AppUsers.AnyAsync(x => x.Id == job.RecipientId && x.SecurityVersion == subscription.SecurityVersion && !x.IsDeleted && x.Status == "Active", ct)
            && await Eligible(job, ct) && await EffectiveDue(job, ct) <= Now.AddSeconds(1);
    }
    public async Task<bool> SendOne(CancellationToken ct)
    {
        Guid id, lease;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var now = Now;
            var attempt = (await db.ReminderPushAttempts.FromSqlInterpolated($"SELECT * FROM \"ReminderPushAttempts\" WHERE ((\"State\" IN ('Pending','Retry') AND \"DueAt\" <= {now}) OR (\"State\"='Dispatching' AND \"LeaseUntil\" < {now})) ORDER BY \"DueAt\" FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct)).SingleOrDefault();
            if (attempt == null) return false;
            if (attempt.State == "Dispatching")
            {
                attempt.State = "Unknown"; attempt.Result = "Worker stopped during dispatch. Await browser acknowledgement; never automatically resend.";
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear(); return true;
            }
            if (!await PushEligible(attempt, ct)) { attempt.State = "Cancelled"; attempt.Result = "Obsolete schedule or revoked recipient/subscription."; }
            else if (!push.Ready) { attempt.State = "SetupRequired"; attempt.Result = push.SetupMessage; }
            else if (attempt.Attempts >= 3) { attempt.State = "Failed"; attempt.Result = "Push retry limit reached; in-app reminder remains available."; }
            else { attempt.State = "Dispatching"; attempt.LeaseId = Guid.NewGuid(); attempt.LeaseUntil = now.AddMinutes(2); attempt.Attempts++; }
            id = attempt.Id; lease = attempt.LeaseId ?? Guid.Empty;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
            var dispatch = attempt.State == "Dispatching"; db.ChangeTracker.Clear(); if (!dispatch) return true;
        }
        // No database transaction is held during external I/O. Recheck immediately before sending.
        var current = await db.ReminderPushAttempts.AsNoTracking().SingleAsync(x => x.Id == id, ct);
        PushResult result;
        if (!await PushEligible(current, ct)) result = new("Cancelled", "Eligibility changed before send.");
        else
        {
            try
            {
                var subscription = await db.BrowserPushSubscriptions.AsNoTracking().SingleAsync(x => x.Id == current.SubscriptionId, ct);
                result = await push.Send(JsonSerializer.Deserialize<BrowserSubscription>(Protector.Unprotect(subscription.ProtectedJson))!, Protector.Unprotect(current.ProtectedReceipt), ct);
            }
            catch (Exception) { result = new("Unknown", "Dispatch result could not be determined; no automatic resend."); }
        }
        await using var finish = await db.Database.BeginTransactionAsync(ct);
        var saved = (await db.ReminderPushAttempts.FromSqlInterpolated($"SELECT * FROM \"ReminderPushAttempts\" WHERE \"Id\"={id} FOR UPDATE").ToListAsync(ct)).Single();
        if (saved.State == "Dispatching" && saved.LeaseId == lease)
        {
            saved.State = result.State; saved.Result = result.Detail; saved.LeaseId = null; saved.LeaseUntil = null;
            if (result.State == "Accepted") saved.AcceptedOn = Now;
            if (result.State == "Retry") saved.DueAt = Now.AddMinutes(Math.Pow(2, saved.Attempts));
            if (result.State == "Gone") { var sub = await db.BrowserPushSubscriptions.SingleAsync(x => x.Id == saved.SubscriptionId, ct); sub.Active = false; }
            await db.SaveChangesAsync(ct);
        }
        await finish.CommitAsync(ct); db.ChangeTracker.Clear(); return true;
    }
}

public sealed class ReminderWorkerHealth
{
    public DateTime? LastCycleUtc { get; set; }
    public string? Error { get; set; }
}
public sealed class ReminderWorker(IServiceScopeFactory scopes, IConfiguration config, ReminderWorkerHealth health, ILogger<ReminderWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Reminders:WorkerEnabled", true)) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                for (var i = 0; i < 20; i++)
                {
                    using var scope = scopes.CreateScope(); var engine = scope.ServiceProvider.GetRequiredService<ReminderEngine>();
                    var expanded = await engine.ExpandOne(stoppingToken);
                    var claim = await engine.Claim(stoppingToken);
                    if (claim.HasValue) await engine.Deliver(claim.Value.Id, claim.Value.Lease, stoppingToken);
                    var sent = await engine.SendOne(stoppingToken);
                    health.LastCycleUtc = DateTime.UtcNow; health.Error = null; FollowUpApi.Common.WorkerPulse.Record("Reminders", true);
                    if (!expanded && !claim.HasValue && !sent) break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception) { FollowUpApi.Common.WorkerPulse.Record("Reminders", false); health.Error = "Reminder worker cannot access/process its queue. Check migrations, database and protected key storage."; logger.LogWarning("Reminder cycle failed; durable work retained. Check database/migrations and Data Protection keys."); }
            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}
