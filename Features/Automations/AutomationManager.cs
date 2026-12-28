using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.WhatsApp;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Automations;

public sealed record RuleWrite(long Version, bool Enabled, string Template, string Language, string Purpose,
    Guid? CourseId, int DelayMinutes, int ReminderMinutes, int StartHour, int EndHour, string TimeZone,
    int DailyCap, int RecipientCap, string FeeTarget, string[]? BodyBindings = null, string UrlBinding = "", string BrochureUrl = "");
public sealed record TestRun(Guid RequestKey, Guid LeadId, Guid SourceId, long SourceVersion, string Phase);
public sealed record AutomationCandidate(Guid LeadId, Guid SourceId, long SourceVersion, string Phase, DateTime TriggerAt, DateTime DueAt);

public sealed class AutomationManager(AppDbContext db, WhatsAppManager whatsapp)
{
    public static readonly string[] Flows = ["Acknowledgement", "Demo", "NoShow", "FeeDue"];
    private static void Require(bool ok, string message, int status = 400) => WhatsAppManager.Require(ok, message, status);
    public async Task Permit(Guid tenant, Guid actor, CancellationToken ct)
        => Require(WhatsAppManager.Manager(await whatsapp.Role(tenant, actor, ct)), "Only owners and admins can manage automations.", 403);

    public static DateTime AllowedAt(DateTime utc, AutomationRule r)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(r.TimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        if (local.Hour >= r.StartHour && local.Hour < r.EndHour) return utc;
        var next = local.Date.AddDays(local.Hour >= r.EndHour ? 1 : 0).AddHours(r.StartHour);
        // DST gaps are skipped; the later UTC occurrence is chosen for ambiguous local times.
        while (zone.IsInvalidTime(next)) next = next.AddMinutes(1);
        return TimeZoneInfo.ConvertTimeToUtc(next, zone);
    }
    public static WhatsAppMessage Draft(AutomationRule r) => new() { Kind = "Template", Template = r.Template, Language = r.Language, Purpose = r.Purpose };
    private async Task<WhatsAppAccount> Ready(AutomationRule r, CancellationToken ct)
    {
        var a = await db.WhatsAppAccounts.SingleOrDefaultAsync(x => x.CompanyId == r.CompanyId, ct);
        Require(a != null && a.Enabled, "Connect WhatsApp before activation.", 409);
        Require(a!.SyncedAt > DateTime.UtcNow.AddHours(-24), "Waiting for managed account/template refresh.", 503);
        AutomationContent.Configuration(a!, r);
        return a!;
    }
    private void Audit(Guid tenant, Guid actor, string detail) => db.WhatsAppEvents.Add(new()
    { CompanyId = tenant, CreatedBy = actor, EventKey = Guid.NewGuid().ToString("N"), Kind = "Automation", Detail = detail });

    public async Task<object> List(Guid tenant, Guid actor, CancellationToken ct)
    {
        await Permit(tenant, actor, ct);
        var rules = await db.AutomationRules.AsNoTracking().Where(x => x.CompanyId == tenant).ToListAsync(ct);
        var rows = Flows.Select(f => rules.SingleOrDefault(x => x.Flow == f) ?? new AutomationRule { CompanyId = tenant, Flow = f, Id = Guid.Empty });
        var account = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant, ct);
        return new { rules = rows, testMode = account?.TestMode ?? true, connected = account?.Enabled == true && account.SyncedAt > DateTime.UtcNow.AddHours(-24),
            templates = account == null ? JsonSerializer.SerializeToElement(Array.Empty<object>()) : JsonSerializer.Deserialize<JsonElement>(account.TemplatesJson),
            courses = await db.Courses.Where(x => x.CompanyId == tenant && !x.IsDeleted).Select(x => new { x.Id, x.CourseName }).ToListAsync(ct),
            policy = "Only events after activation. Map approved positional body fields, one URL button and an optional course brochure document. Filled previews are checked again before dispatch. No automatic resend after unknown acceptance." };
    }
    public async Task<object> Save(Guid tenant, Guid actor, string flow, RuleWrite input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await whatsapp.Lock(tenant, ct); await Permit(tenant, actor, ct);
        Require(Flows.Contains(flow), "Unknown predefined flow.");
        Require(input.DelayMinutes is >= 0 and <= 43200 && input.ReminderMinutes is >= 1 and <= 10080 && input.StartHour is >= 0 and <= 23 && input.EndHour > input.StartHour && input.EndHour <= 24
            && input.DailyCap is >= 1 and <= 1000 && input.RecipientCap is >= 1 and <= 10 && input.FeeTarget is "Deposit" or "Balance" && input.Purpose is "Utility" or "Marketing", "Check timing, allowed hours, caps, purpose and fee target.");
        Require(input.Template.Length <= 512 && input.Language.Length <= 32 && input.TimeZone.Length <= 100, "Configuration values too long.");
        try { _ = TimeZoneInfo.FindSystemTimeZoneById(input.TimeZone); } catch (TimeZoneNotFoundException) { throw new WorkspaceException(400, "Select a valid institute timezone."); }
        if (input.CourseId.HasValue) Require(await db.Courses.AnyAsync(x => x.CompanyId == tenant && x.Id == input.CourseId && !x.IsDeleted, ct), "Course not found.", 404);
        var rule = await db.AutomationRules.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Flow == flow, ct);
        Require((rule?.Version ?? 0) == input.Version, "Automation changed. Refresh and review before saving.", 409);
        if (rule == null) { rule = new() { CompanyId = tenant, Flow = flow, CreatedBy = actor }; db.Add(rule); }
        else rule.Version++;
        var wasEnabled = rule.Enabled;
        rule.Enabled = input.Enabled; rule.Template = input.Template.Trim(); rule.Language = input.Language.Trim(); rule.Purpose = input.Purpose;
        rule.CourseId = input.CourseId; rule.DelayMinutes = input.DelayMinutes; rule.ReminderMinutes = input.ReminderMinutes;
        rule.StartHour = input.StartHour; rule.EndHour = input.EndHour; rule.TimeZone = input.TimeZone; rule.DailyCap = input.DailyCap;
        rule.RecipientCap = input.RecipientCap; rule.FeeTarget = input.FeeTarget; rule.UpdatedBy = actor; rule.UpdatedOn = DateTime.UtcNow;
        Require((input.BodyBindings?.Length ?? 0) <= 20 && (input.BodyBindings ?? []).All(TemplateComponents.Fields.Contains) && input.UrlBinding is "" or "PaymentUrl" or "BrochureUrl" && input.BrochureUrl.Length <= 2000, "Invalid template field mapping.");
        rule.BodyBindingsJson = JsonSerializer.Serialize(input.BodyBindings ?? []); rule.UrlBinding = input.UrlBinding; rule.BrochureUrl = input.BrochureUrl.Trim();
        // Every explicit configuration revision starts a new forward-only activation window.
        rule.ActivatedAt = DateTime.UtcNow;
        if (rule.Enabled) await Ready(rule, ct);
        Audit(tenant, actor, flow + " v" + rule.Version + (rule.Enabled ? " enabled" : " paused") + "; previous pending work invalidated; was enabled=" + wasEnabled);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return rule;
    }

    // Reconciliation reads committed business rows. A crash between the business commit and this
    // scan cannot lose a trigger. Unique source-version-phase keys make restart/replay safe.
    public async Task<List<AutomationCandidate>> Candidates(AutomationRule r, int page, bool pendingOnly, CancellationToken ct)
    {
        var tenant = r.CompanyId; var skip = (Math.Clamp(page, 1, 100000) - 1) * 50;
        if (r.Flow == "Acknowledgement")
        {
            var q = db.Leads.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.CreatedOn >= r.ActivatedAt && (r.CourseId == null || x.CourseId == r.CourseId));
            if (pendingOnly) q = q.Where(x => !db.AutomationRuns.Any(a => a.RuleId == r.Id && a.SourceId == x.Id && a.Phase == "Acknowledgement" && !a.IsTest));
            return (await q.OrderBy(x => x.CreatedOn).ThenBy(x => x.Id).Skip(skip).Take(50).ToListAsync(ct))
                .Select(x => new AutomationCandidate(x.Id, x.Id, 1, "Acknowledgement", x.CreatedOn, x.CreatedOn.AddMinutes(r.DelayMinutes))).ToList();
        }
        if (r.Flow == "FeeDue")
        {
            var q = db.FeeAccounts.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.CreatedOn >= r.ActivatedAt);
            if (pendingOnly) q = q.Where(x => !db.AutomationRuns.Any(a => a.RuleId == r.Id && a.SourceId == x.Id && a.SourceVersion == x.Version && a.Phase == "FeeDue" && !a.IsTest));
            return (await q.OrderBy(x => x.CreatedOn).ThenBy(x => x.Id).Skip(skip).Take(50).ToListAsync(ct))
                .Select(x => new AutomationCandidate(x.LeadId, x.Id, x.Version, "FeeDue", x.CreatedOn, (x.DueAt ?? x.CreatedOn).AddMinutes(r.DelayMinutes))).ToList();
        }
        var demos = db.DemoBookings.Where(x => x.CompanyId == tenant && !x.IsDeleted && (x.UpdatedOn ?? x.CreatedOn) >= r.ActivatedAt && (r.CourseId == null || x.CourseId == r.CourseId) && x.Outcome == (r.Flow == "Demo" ? "Booked" : "No-show"));
        if (pendingOnly) demos = demos.Where(x => !db.AutomationRuns.Any(a => a.RuleId == r.Id && a.SourceId == x.Id && a.SourceVersion == x.Version && a.Phase == (r.Flow == "Demo" ? "Confirmation" : "NoShow") && !a.IsTest));
        var items = await demos.OrderBy(x => x.CreatedOn).ThenBy(x => x.Id).Skip(skip).Take(50).ToListAsync(ct);
        return items.SelectMany(x => r.Flow == "Demo" ? new[] {
            new AutomationCandidate(x.LeadId, x.Id, x.Version, "Confirmation", x.UpdatedOn ?? x.CreatedOn, (x.UpdatedOn ?? x.CreatedOn).AddMinutes(r.DelayMinutes)),
            new AutomationCandidate(x.LeadId, x.Id, x.Version, "Reminder", x.UpdatedOn ?? x.CreatedOn, x.StartsAt.AddMinutes(-r.ReminderMinutes)) }
            : new[] { new AutomationCandidate(x.LeadId, x.Id, x.Version, "NoShow", x.UpdatedOn ?? x.CreatedOn, (x.UpdatedOn ?? x.CreatedOn).AddMinutes(r.DelayMinutes)) }).ToList();
    }
    private async Task<AutomationRun> RunFor(AutomationRule r, AutomationCandidate c, CancellationToken ct)
    {
        var lead = await db.Leads.SingleAsync(x => x.CompanyId == r.CompanyId && x.Id == c.LeadId, ct);
        return new() { CompanyId = r.CompanyId, RuleId = r.Id, RuleVersion = r.Version, LeadId = c.LeadId, SourceId = c.SourceId, SourceVersion = c.SourceVersion,
            Phase = c.Phase, TriggerAt = c.TriggerAt, DueAt = AllowedAt(c.DueAt, r), CourseId = lead.CourseId, IntakeId = lead.IntakeId, CreatedBy = r.UpdatedBy ?? r.CreatedBy };
    }

    public async Task<(string Reason, WhatsAppConversation? Conversation)> Eligibility(AutomationRule r, AutomationRun run, CancellationToken ct, bool preview = false)
    {
        var t = r.CompanyId;
        if ((!r.Enabled && !run.IsTest && !preview) || r.Version != run.RuleVersion) return ("Flow paused or configuration changed", null);
        var lead = await db.Leads.SingleOrDefaultAsync(x => x.CompanyId == t && x.Id == run.LeadId && !x.IsDeleted, ct);
        if (lead == null) return ("Enquiry removed", null);
        if (lead.CourseId != run.CourseId || lead.IntakeId != run.IntakeId || (r.CourseId != null && r.CourseId != lead.CourseId)) return ("Course/intake changed or outside rule scope", null);
        if (r.Flow != "FeeDue" && lead.Status is "Won" or "Lost") return ("Sales enquiry closed", null);
        if (run.TriggerAt < DateTime.UtcNow.AddDays(-7)) return ("Expired after seven days; manual review required", null);
        if (r.Flow is "Demo" or "NoShow")
        {
            var demo = await db.DemoBookings.SingleOrDefaultAsync(x => x.CompanyId == t && x.Id == run.SourceId && x.LeadId == lead.Id && !x.IsDeleted, ct);
            if (demo == null || demo.Version != run.SourceVersion || demo.Outcome != (r.Flow == "Demo" ? "Booked" : "No-show")) return ("Demo cancelled, rescheduled or outcome changed", null);
            if (r.Flow == "Demo" && demo.StartsAt <= DateTime.UtcNow) return ("Demo already started", null);
            if (r.Flow == "NoShow" && await db.DemoBookings.AnyAsync(x => x.CompanyId == t && x.LeadId == lead.Id && x.Id != demo.Id && x.Outcome == "Booked" && x.StartsAt > DateTime.UtcNow, ct)) return ("Replacement demo already booked", null);
        }
        if (r.Flow == "FeeDue")
        {
            var fee = await db.FeeAccounts.SingleOrDefaultAsync(x => x.CompanyId == t && x.Id == run.SourceId && x.LeadId == lead.Id && !x.IsDeleted, ct);
            if (fee == null || fee.Version != run.SourceVersion) return ("Fee plan changed", null);
            if (!await db.Admissions.AnyAsync(x => x.CompanyId == t && x.Id == fee.AdmissionId && !x.IsDeleted && (x.State == "Pending" || x.State == "Confirmed"), ct)) return ("Admission no longer active", null);
            var totals = FinanceManager.Totals(fee, await db.FeeEntries.Where(x => x.CompanyId == t && x.FeeAccountId == fee.Id && x.Mode != "test").ToListAsync(ct));
            if (totals.Outstanding == 0 || r.FeeTarget == "Deposit" && (fee.DepositPaise == 0 || totals.DepositReceived >= fee.DepositPaise)) return ("Relevant fee/token already paid or not required", null);
        }
        // Never guess which of multiple contacts is the intended recipient. Use the enquiry's
        // selected canonical contact only, and verify its applicant relationship again at send.
        var phone = await db.ContactPoints.Where(x => x.CompanyId == t && x.Id == lead.ContactPointId && !x.IsDeleted).Select(x => x.CanonicalValue).SingleOrDefaultAsync(ct);
        if (string.IsNullOrEmpty(phone)) return ("No resolved enquiry contact", null);
        var conversation = await db.WhatsAppConversations.SingleOrDefaultAsync(x => x.CompanyId == t && x.Recipient == phone.TrimStart('+'), ct);
        if (conversation == null) return ("Consent/recipient setup required in Inbox", null);
        if (run.ConversationId != null && run.ConversationId != conversation.Id) return ("Enquiry recipient changed", conversation);
        if (conversation.LastInboundAt >= run.TriggerAt || await db.WhatsAppMessages.AnyAsync(x => x.CompanyId == t && x.ConversationId == conversation.Id && x.Direction == "Incoming" && x.CreatedOn >= run.TriggerAt, ct)) return ("Recipient replied; human review required", conversation);
        if (await db.LeadFollowUps.AnyAsync(x => x.CompanyId == t && x.LeadId == lead.Id && x.CreatedOn > run.TriggerAt, ct)
            || await db.WhatsAppEvents.AnyAsync(x => x.CompanyId == t && x.ConversationId == conversation.Id && x.Kind == "Handoff/note" && x.CreatedOn > run.TriggerAt, ct)
            || await db.WhatsAppMessages.AnyAsync(x => x.CompanyId == t && x.ConversationId == conversation.Id && x.Direction == "Outgoing" && x.AutomationRunId == null && x.CreatedOn > run.TriggerAt, ct)) return ("Staff intervention; sequence paused for review", conversation);
        try
        {
            await Permit(t, run.CreatedBy ?? Guid.Empty, ct);
            var account = await Ready(r, ct);
            await whatsapp.CheckLead(t, run.CreatedBy ?? Guid.Empty, conversation, lead.Id, true, ct);
            var message = Draft(r); message.AutomationRunId = run.Id;
            var content = await new AutomationContent(db).Render(r, run, account, ct);
            message.Body = content.Body; message.ComponentsJson = content.ComponentsJson;
            await whatsapp.Eligible(account, conversation, message, ct);
            if (run.IsTest) Require(account.TestMode && account.TestRecipients.Split(',').Contains(conversation.Recipient), "Selected test requires test mode and an explicitly allowlisted recipient.", 409);
        }
        catch (WorkspaceException ex) { return (ex.Message, conversation); }
        return ("", conversation);
    }
    public async Task<string> CapReason(AutomationRule rule, AutomationRun run, Guid conversation, CancellationToken ct)
    {
        var account = await db.WhatsAppAccounts.SingleAsync(x => x.CompanyId == rule.CompanyId, ct);
        var now = DateTime.UtcNow; var zone = TimeZoneInfo.FindSystemTimeZoneById(rule.TimeZone);
        var day = TimeZoneInfo.ConvertTimeToUtc(TimeZoneInfo.ConvertTimeFromUtc(now, zone).Date, zone);
        var messages = db.WhatsAppMessages.Where(x => x.CompanyId == rule.CompanyId && x.Direction == "Outgoing" && x.State != "Suppressed" && x.Id != run.MessageId);
        if (await messages.CountAsync(x => x.CreatedOn >= now.Date, ct) >= account.DailyLimit) return "Account daily usage cap reached";
        if (await messages.CountAsync(x => x.CreatedOn >= day && db.AutomationRuns.Any(a => a.Id == x.AutomationRunId && a.RuleId == rule.Id), ct) >= rule.DailyCap) return "Flow daily usage cap reached";
        if (await messages.CountAsync(x => x.ConversationId == conversation && x.CreatedOn >= now.AddHours(-24), ct) >= rule.RecipientCap) return "Shared-recipient rolling 24-hour frequency cap reached";
        return "";
    }
    public async Task<object> Preview(Guid tenant, Guid actor, string flow, int page, CancellationToken ct)
    {
        await Permit(tenant, actor, ct);
        var rule = await db.AutomationRules.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Flow == flow, ct) ?? throw new WorkspaceException(400, "Save a paused configuration first.");
        var candidates = await Candidates(rule, page, false, ct); var rows = new List<object>();
        foreach (var candidate in candidates)
        {
            var run = await RunFor(rule, candidate, ct);
            var check = await Eligibility(rule, run, ct, true);
            var old = await db.AutomationRuns.AnyAsync(x => x.RuleId == rule.Id && x.SourceId == candidate.SourceId && x.SourceVersion == candidate.SourceVersion && x.Phase == candidate.Phase && !x.IsTest, ct);
            var reason = old ? "Already scheduled/processed; no duplicate action" : check.Reason;
            if (reason == "" && check.Conversation != null) reason = await CapReason(rule, run, check.Conversation.Id, ct);
            var lead = await db.Leads.SingleAsync(x => x.CompanyId == tenant && x.Id == candidate.LeadId, ct);
            RenderedTemplate? filled = null; bool? testMode = null;
            if (check.Reason == "") { var account = await Ready(rule, ct); testMode = account.TestMode; filled = await new AutomationContent(db).Render(rule, run, account, ct); }
            rows.Add(new { candidate, student = lead.LeadName, recipient = check.Conversation?.Recipient, dueAt = run.DueAt, eligible = reason == "", filled, testMode, reason = reason == "" ? "Eligible at this instant; checked again before sending" : reason });
        }
        return new { page, more = candidates.Count >= (flow == "Demo" ? 100 : 50), rows, note = "Dry run only. Test execution also requires test mode and allowlist. No past enquiries are reactivated. Paused rules do not send." };
    }
    public async Task<object> Test(Guid tenant, Guid actor, string flow, TestRun input, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await whatsapp.Lock(tenant, ct); await Permit(tenant, actor, ct);
        Require(input.RequestKey != Guid.Empty, "Test request identity required.");
        var existing = await db.AutomationRuns.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.TestRequestId == input.RequestKey, ct);
        if (existing != null) { Require(existing.LeadId == input.LeadId && existing.SourceId == input.SourceId && existing.SourceVersion == input.SourceVersion, "Test identity reused for different input.", 409); return existing; }
        var rule = await db.AutomationRules.SingleAsync(x => x.CompanyId == tenant && x.Flow == flow, ct);
        // Test only actual trigger candidates, not an arbitrary phone/tenant supplied by the client.
        AutomationCandidate? selected = null;
        for (var page = 1; page <= 1000 && selected == null; page++)
        {
            var candidates = await Candidates(rule, page, false, ct);
            selected = candidates.FirstOrDefault(x => x.LeadId == input.LeadId && x.SourceId == input.SourceId && x.SourceVersion == input.SourceVersion && x.Phase == input.Phase);
            if (candidates.Count < (flow == "Demo" ? 100 : 50)) break;
        }
        Require(selected != null, "Trigger not found or no longer current.", 404);
        var run = await RunFor(rule, selected!, ct); run.IsTest = true; run.TestRequestId = input.RequestKey; run.Phase = "Test:" + input.RequestKey; run.CreatedBy = actor;
        var eligibility = await Eligibility(rule, run, ct); Require(eligibility.Reason == "", eligibility.Reason, 409);
        run.DueAt = AllowedAt(DateTime.UtcNow, rule); db.Add(run); Audit(tenant, actor, "Selected allowlisted test queued for " + flow);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return run;
    }
    public async Task<object> History(Guid tenant, Guid actor, int page, CancellationToken ct)
    {
        await Permit(tenant, actor, ct);
        return await (from r in db.AutomationRuns.AsNoTracking() where r.CompanyId == tenant
            join rule in db.AutomationRules on r.RuleId equals rule.Id
            join lead in db.Leads on r.LeadId equals lead.Id
            join m in db.WhatsAppMessages on r.MessageId equals m.Id into messages
            from message in messages.DefaultIfEmpty()
            orderby r.CreatedOn descending, r.Id
            select new { r.Id, rule.Flow, student = lead.LeadName, r.Phase, r.DueAt, r.IsTest, state = message == null ? r.State : message.State, result = message == null ? r.Result : message.Result, r.CreatedOn })
            .Skip((Math.Clamp(page, 1, 100000) - 1) * 50).Take(50).ToListAsync(ct);
    }
    public async Task<object> PauseRun(Guid tenant, Guid actor, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await whatsapp.Lock(tenant, ct); await Permit(tenant, actor, ct);
        var r = await db.AutomationRuns.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id, ct) ?? throw new WorkspaceException(404, "Run not found.");
        var message = r.MessageId == null ? null : await db.WhatsAppMessages.SingleAsync(x => x.CompanyId == tenant && x.Id == r.MessageId, ct);
        Require(message == null || message.State is "Queued" or "Waiting", "Already dispatched; a provider request cannot be recalled.", 409);
        r.State = "Suppressed"; r.Result = "Paused by staff; no automatic resumption";
        if (message != null) { message.State = "Suppressed"; message.Result = r.Result; message.Version++; }
        Audit(tenant, actor, "Paused automation run " + r.Id); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return r;
    }
    public async Task Work(CancellationToken ct)
    {
        var rules = await db.AutomationRules.AsNoTracking().Where(x => x.Enabled).Select(x => new { x.Id, x.CompanyId }).ToListAsync(ct);
        foreach (var item in rules)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct); await whatsapp.Lock(item.CompanyId, ct);
            var rule = await db.AutomationRules.SingleAsync(x => x.Id == item.Id, ct);
            if (rule.Enabled) foreach (var candidate in await Candidates(rule, 1, true, ct)) db.Add(await RunFor(rule, candidate, ct));
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear();
        }
        var due = await db.AutomationRuns.AsNoTracking().Where(x => (x.State == "Scheduled" || x.State == "Waiting") && x.DueAt <= DateTime.UtcNow).OrderBy(x => x.DueAt).Take(50).ToListAsync(ct);
        foreach (var item in due)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct); await whatsapp.Lock(item.CompanyId, ct);
            var run = await db.AutomationRuns.SingleAsync(x => x.Id == item.Id, ct);
            if (run.State is not ("Scheduled" or "Waiting")) continue;
            var rule = await db.AutomationRules.SingleAsync(x => x.Id == run.RuleId && x.CompanyId == run.CompanyId, ct);
            var check = await Eligibility(rule, run, ct); var reason = check.Reason;
            if (reason == "") reason = await CapReason(rule, run, check.Conversation!.Id, ct);
            if (reason != "") { run.State = Temporary(reason) ? "Waiting" : "Suppressed"; if (run.State == "Waiting") run.DueAt = DateTime.UtcNow.AddMinutes(5); run.Result = reason; }
            else
            {
                run.ConversationId = check.Conversation!.Id; var m = Draft(rule);
                m.CompanyId = run.CompanyId; m.ConversationId = check.Conversation.Id;
                // Automation context stays manager-only: assignment never grants a shared thread.
                m.LeadId = null; m.CreatedBy = run.CreatedBy; m.AutomationRunId = run.Id;
                m.Direction = "Outgoing"; m.State = "Queued"; m.NotBefore = AllowedAt(DateTime.UtcNow, rule);
                var content = await new AutomationContent(db).Render(rule, run, await Ready(rule, ct), ct);
                m.Body = content.Body; m.ComponentsJson = content.ComponentsJson;
                run.MessageId = m.Id; run.State = "Queued"; run.Result = "Queued, not delivered"; db.Add(m);
            }
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear();
        }
    }
    // Called under the same tenant lock as the existing provider dispatch claim.
    public async Task<bool> BeforeSend(WhatsAppMessage message, CancellationToken ct)
    {
        if (message.AutomationRunId == null) return true;
        var run = await db.AutomationRuns.SingleAsync(x => x.CompanyId == message.CompanyId && x.Id == message.AutomationRunId, ct);
        var rule = await db.AutomationRules.SingleAsync(x => x.CompanyId == message.CompanyId && x.Id == run.RuleId, ct);
        var check = await Eligibility(rule, run, ct); var reason = run.State == "Suppressed" ? run.Result : check.Reason;
        if (reason == "") reason = await CapReason(rule, run, message.ConversationId, ct);
        if (reason == "")
        {
            var content = await new AutomationContent(db).Render(rule, run, await Ready(rule, ct), ct);
            if (content.Body != message.Body || content.ComponentsJson != message.ComponentsJson) reason = "Template content, appointment or payment values changed; review a new preview.";
        }
        if (reason != "") { message.State = Temporary(reason) ? "Waiting" : "Suppressed"; if (message.State == "Waiting") message.NotBefore = DateTime.UtcNow.AddMinutes(5); message.Result = reason; run.State = message.State == "Waiting" ? "Queued" : "Suppressed"; run.Result = reason; message.Version++; return false; }
        var allowed = AllowedAt(DateTime.UtcNow, rule);
        if (allowed > DateTime.UtcNow) { message.NotBefore = allowed; message.Result = "Waiting for institute working hours"; return false; }
        return true;
    }
    private static bool Temporary(string reason) => reason == "Waiting for managed account/template refresh."
        || reason is "Account daily usage cap reached" or "Flow daily usage cap reached" or "Shared-recipient rolling 24-hour frequency cap reached";
}

public sealed class AutomationWorker(IServiceScopeFactory factory, ILogger<AutomationWorker> logger, IConfiguration config) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!config.GetValue("Automations:WorkerEnabled", true)) return;
        while (!ct.IsCancellationRequested)
        {
            try { using var scope = factory.CreateScope(); await scope.ServiceProvider.GetRequiredService<AutomationManager>().Work(ct); FollowUpApi.Common.WorkerPulse.Record("Automations", true); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { FollowUpApi.Common.WorkerPulse.Record("Automations", false); logger.LogWarning("Automation reconciliation needs attention ({Type}); committed work retained", ex.GetType().Name); }
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
    }
}
