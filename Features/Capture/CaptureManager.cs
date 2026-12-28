using System.Net.Mail;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Leads;
using FollowUpApi.Features.Reminders;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using QRCoder;

namespace FollowUpApi.Features.Capture;

public sealed class CaptureManager(AppDbContext db, ICompanyAccessService access, IConfiguration config,
    IDataProtectionProvider protection, TimeProvider clock)
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;
    private IDataProtector Protector => protection.CreateProtector("FollowUp.Capture.Challenge.v1");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public const string WhatsAppWording = "I agree to receive this institute's WhatsApp acknowledgement and relevant course, demo and fee follow-ups for my enquiry. This does not include unrelated marketing. I can reply STOP to withdraw.";
    private static T Read<T>(string json) => JsonSerializer.Deserialize<T>(json, Json)!;
    private static string Write(object value) => JsonSerializer.Serialize(value, Json);
    private ApplicantCompatibility Identity => new(db, config);
    private Task Lock(Guid tenant, CancellationToken ct) => Identity.LockAsync(tenant, ct);
    private async Task Owner(Guid tenant, Guid actor, CancellationToken ct)
    {
        if (!await access.HasCapabilityAsync(tenant, actor, "integrations.manage", ct))
            throw new WorkspaceException(403, "Only an active institute owner can manage capture.");
    }
    private async Task<CaptureForm> PublicForm(string key, CancellationToken ct)
    {
        if (key.Length is < 20 or > 80) throw new WorkspaceException(404, "This enquiry form is unavailable.");
        return await db.CaptureForms.SingleOrDefaultAsync(x => x.PublicKey == key && !x.IsDeleted
            && db.Companies.Any(c => c.Id == x.CompanyId && !c.IsDeleted && c.Status == "Active"), ct)
            ?? throw new WorkspaceException(404, "This enquiry form is unavailable.");
    }
    private string? PublicUrl(CaptureForm form)
    {
        var value = config["Capture:PublicFrontendUrl"];
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0
            || uri.Query.Length > 0 || uri.Fragment.Length > 0 || (uri.Scheme != "https" && !(uri.Scheme == "http" && uri.IsLoopback))) return null;
        return value!.TrimEnd('/') + "/#/enquire?form=" + form.PublicKey;
    }
    public async Task<object> Catalog(Guid tenant, Guid actor, CancellationToken ct)
    {
        await Owner(tenant, actor, ct);
        return new {
            courses = await db.Courses.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active").Select(x => new { x.Id, name = x.CourseName }).ToListAsync(ct),
            sources = await db.LeadSources.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active").Select(x => new { x.Id, name = x.SourceName }).ToListAsync(ct),
            members = await db.LinkCompanyUsers.Where(x => x.CompanyId == tenant && !x.IsDeleted && x.Status == "Active"
                && db.AppUsers.Any(u => u.Id == x.UserId && !u.IsDeleted && u.Status == "Active")).Select(x => new { id = x.UserId, name = db.AppUsers.Where(u => u.Id == x.UserId).Select(u => u.Name).First(), x.Role }).ToListAsync(ct),
            meta = "Deferred — Meta Lead Ads is not selected or connected."
        };
    }
    public async Task<object> Forms(Guid tenant, Guid actor, CancellationToken ct)
    {
        await Owner(tenant, actor, ct);
        var forms = await db.CaptureForms.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted).OrderByDescending(x => x.CreatedOn).Take(100).ToListAsync(ct);
        return forms.Select(f => new { f.Id, f.PublicKey, f.Title, f.Description, f.BrandName, f.ConsentText, f.SourceId, f.Campaign,
            courseIds = Read<Guid[]>(f.CourseIdsJson), f.AllowIntake, f.AllowEmail, f.AllowWhatsApp, f.Active, f.Version, rules = Read<AssignmentRule[]>(f.AssignmentJson),
            url = PublicUrl(f), setup = PublicUrl(f) == null ? "Configure Capture:PublicFrontendUrl before sharing links/QR." : "URL configured; live deployment not verified." });
    }
    public async Task<object> Save(Guid tenant, Guid actor, Guid? id, FormWrite r, CancellationToken ct)
    {
        await Owner(tenant, actor, ct);
        if (string.IsNullOrWhiteSpace(r.Title) || r.Title.Length > 100 || string.IsNullOrWhiteSpace(r.BrandName) || r.BrandName.Length > 100
            || (r.Description?.Length ?? 0) > 1000 || string.IsNullOrWhiteSpace(r.ConsentText) || r.ConsentText.Length > 500 || (r.Campaign?.Length ?? 0) > 150
            || r.CourseIds == null || r.CourseIds.Length is < 1 or > 100 || r.Rules == null || r.Rules.Length > 30)
            throw new WorkspaceException(400, "Provide a title, institute name, permission explanation, 1–100 courses and at most 30 assignment rules.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        if (!await db.LeadSources.AnyAsync(x => x.CompanyId == tenant && x.Id == r.SourceId && !x.IsDeleted && x.Status == "Active", ct)
            || await db.Courses.CountAsync(x => x.CompanyId == tenant && r.CourseIds.Contains(x.Id) && !x.IsDeleted && x.Status == "Active", ct) != r.CourseIds.Distinct().Count())
            throw new WorkspaceException(400, "Choose active courses and a source belonging to this institute.");
        if (r.Rules.Any(x => x == null)) throw new WorkspaceException(400, "Assignment rules must not contain empty entries.");
        if (r.Rules.GroupBy(x => x.CourseId).Any(x => x.Count() > 1)) throw new WorkspaceException(400, "Use one team rule per course and at most one default team rule.");
        foreach (var rule in r.Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.TeamName) || rule.TeamName.Length > 80 || rule.Members == null || rule.Members.Length is < 1 or > 50
                || rule.CourseId.HasValue && !r.CourseIds.Contains(rule.CourseId.Value))
                throw new WorkspaceException(400, "Each rule needs a team name, 1–50 members and an allowed course (or default).");
            foreach (var member in rule.Members.Distinct())
                if ((await access.CheckAccessAsync(tenant, member, ["Owner","Admin","Counsellor","Staff"], ct)).Status != CompanyAccessStatus.Granted)
                    throw new WorkspaceException(400, "A selected team member is unavailable in this institute.");
        }
        CaptureForm form;
        if (id.HasValue)
        {
            form = await db.CaptureForms.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && !x.IsDeleted, ct)
                ?? throw new WorkspaceException(404, "Form not found.");
            if (form.Version != r.Version) throw new WorkspaceException(409, "Form changed. Refresh and review.");
            form.Version++;
        }
        else
        {
            if (await db.CaptureForms.CountAsync(x => x.CompanyId == tenant && !x.IsDeleted, ct) >= 100) throw new WorkspaceException(400, "Institute form limit reached (100). Edit an existing form.");
            form = new CaptureForm { CompanyId = tenant, PublicKey = WebPushTransport.Token(), CreatedBy = actor };
            db.Add(form);
        }
        form.Title = r.Title.Trim(); form.BrandName = r.BrandName.Trim(); form.Description = r.Description?.Trim() ?? "";
        form.ConsentText = r.ConsentText.Trim(); form.SourceId = r.SourceId; form.Campaign = r.Campaign?.Trim() ?? "";
        form.CourseIdsJson = Write(r.CourseIds.Distinct()); form.AssignmentJson = Write(r.Rules); form.AllowEmail = r.AllowEmail; form.AllowIntake = r.AllowIntake;
        form.Active = r.Active; form.UpdatedBy = actor; form.UpdatedOn = Now;
        form.AllowWhatsApp = r.AllowWhatsApp;
        db.Add(new CaptureAudit { CompanyId = tenant, FormId = form.Id, CreatedBy = actor, Action = "Form configuration", Detail = Write(r) });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return new { form.Id, form.Version };
    }
    public async Task<object> Public(string key, CancellationToken ct)
    {
        var f = await PublicForm(key, ct);
        if (!f.Active) throw new WorkspaceException(404, "This enquiry form is currently closed.");
        var ids = Read<Guid[]>(f.CourseIdsJson);
        var courses = await db.Courses.Where(x => x.CompanyId == f.CompanyId && ids.Contains(x.Id) && !x.IsDeleted && x.Status == "Active").Select(x => new { x.Id, name = x.CourseName }).ToListAsync(ct);
        var activeIds = courses.Select(x => x.Id).ToArray();
        return new { f.Title, f.Description, f.BrandName, f.ConsentText, f.AllowEmail, f.AllowIntake, f.AllowWhatsApp, whatsAppConsentText = WhatsAppWording, courses,
            intakes = await db.CourseIntakes.Where(x => f.AllowIntake && x.CompanyId == f.CompanyId && activeIds.Contains(x.CourseId) && !x.IsDeleted && x.State == "Active").Select(x => new { x.Id, x.CourseId, x.Name }).ToListAsync(ct),
            challenge = Protector.Protect(Write(new CaptureChallenge(f.Id, f.Version, Now))), region = Identity.Region };
    }
    public async Task<string> Qr(string key, CancellationToken ct)
    {
        var f = await PublicForm(key, ct);
        if (!f.Active) throw new WorkspaceException(404, "Form closed.");
        var url = PublicUrl(f) ?? throw new WorkspaceException(400, "Public frontend URL setup required.");
        using var generator = new QRCodeGenerator(); using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        using var image = new SvgQRCode(data); return image.GetGraphic(5);
    }
    private static CaptureInput Clean(CaptureInput r) => r with { Name = r.Name?.Trim() ?? "", Phone = r.Phone?.Trim() ?? "", Email = r.Email?.Trim() ?? "", Website = r.Website ?? "", Relationship = r.Relationship ?? "" };
    private static string Payload(CaptureInput r) => Write(new { r.EventKey, r.Name, r.Phone, r.CourseId, r.IntakeId, r.Email, r.Relationship, r.ContactPermission, r.Website, r.WhatsAppPermission });
    private async Task<string?> Validate(CaptureForm f, CaptureInput r, bool recovery, CancellationToken ct)
    {
        if (!f.Active) return "Form is closed.";
        if (r.Name.Length is < 2 or > 150 || r.Phone.Length > 50 || (r.Email?.Length ?? 0) > 254 || r.Relationship is not ("Self" or "Parent" or "Guardian"))
            return "Enter a name (2–150 characters), valid phone and contact relationship.";
        if (PhoneIdentity.Parse(r.Phone, Identity.Region).Canonical == null) return "Enter a valid phone number with country code when outside " + Identity.Region + ".";
        if (!r.ContactPermission) return "Contact permission is required to request counselling.";
        if (r.WhatsAppPermission && !f.AllowWhatsApp) return "WhatsApp permission is not enabled on this form. Reload and review the current form.";
        if (!string.IsNullOrEmpty(r.Website)) return "Spam check failed.";
        if (!f.AllowEmail && !string.IsNullOrEmpty(r.Email) || !string.IsNullOrEmpty(r.Email) && !MailAddress.TryCreate(r.Email, out _)) return "Email is invalid or not enabled on this form.";
        if (!Read<Guid[]>(f.CourseIdsJson).Contains(r.CourseId) || !await db.Courses.AnyAsync(x => x.CompanyId == f.CompanyId && x.Id == r.CourseId && !x.IsDeleted && x.Status == "Active", ct))
            return "Selected course is not available on this form.";
        if (r.IntakeId.HasValue && (!f.AllowIntake || !await db.CourseIntakes.AnyAsync(x => x.CompanyId == f.CompanyId && x.Id == r.IntakeId && x.CourseId == r.CourseId && !x.IsDeleted && x.State == "Active", ct)))
            return "Selected intake is not available for this course.";
        if (!await db.LeadSources.AnyAsync(x => x.CompanyId == f.CompanyId && x.Id == f.SourceId && !x.IsDeleted && x.Status == "Active", ct)) return "The institute must reactivate this form's source.";
        if (!recovery)
        {
            try {
                var c = Read<CaptureChallenge>(Protector.Unprotect(r.Challenge ?? ""));
                if (c.FormId != f.Id || c.Version != f.Version || c.Issued > Now.AddSeconds(-2) || c.Issued < Now.AddHours(-2)) return "Form expired or submitted too quickly. Reload the form and retry.";
            } catch { return "Form validation expired. Reload the form and retry."; }
        }
        return null;
    }
    public async Task<object> Submit(string key, CaptureInput input, CancellationToken ct)
    {
        var f = await PublicForm(key, ct); var r = Clean(input);
        if (r.EventKey == Guid.Empty || r.Name.Length > 1000 || r.Phone.Length > 1000 || (r.Email?.Length ?? 0) > 1000 || (r.Website?.Length ?? 0) > 1000)
            throw new WorkspaceException(400, "Invalid or oversized submission.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(f.CompanyId, ct);
        await db.Entry(f).ReloadAsync(ct);
        var hash = WebPushTransport.Hash(Payload(r));
        var prior = await db.CaptureEvents.SingleOrDefaultAsync(x => x.FormId == f.Id && x.EventKey == r.EventKey, ct);
        if (prior != null)
        {
            // Additive fields default to false when reading an older saved contract.
            // Compare the original (never corrected) evidence to preserve legacy replay identity.
            if (prior.PayloadHash != hash && WebPushTransport.Hash(Payload(Read<CaptureInput>(prior.OriginalJson))) != hash)
            {
                db.Add(new CaptureAudit { CompanyId = f.CompanyId, FormId = f.Id, EventId = prior.Id, Action = "Conflicting replay", Detail = "Same event key with different content; original unchanged." });
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); throw new WorkspaceException(409, "This submission reference was already used. Start a new enquiry for different information.");
            }
            if (prior.State == "Accepted") return new { accepted = true, message = "Your enquiry has been received. The institute will review it." };
            throw new WorkspaceException(400, "This submission needs correction. Review the fields and submit as a new enquiry.");
        }
        // Persistent per-form cap survives restarts/replicas. Edge/IP controls complement it.
        if (await db.CaptureEvents.CountAsync(x => x.FormId == f.Id && x.CreatedOn > Now.AddHours(-1), ct) >= 200)
            throw new WorkspaceException(429, "This form is receiving too many submissions. Please try later.");
        var record = new CaptureEvent { CompanyId = f.CompanyId, FormId = f.Id, EventKey = r.EventKey, PayloadHash = hash, OriginalJson = Payload(r),
            EffectiveJson = Payload(r), SourceId = f.SourceId, Campaign = f.Campaign, FormVersion = f.Version, ConsentText = f.ConsentText,
            ContactPermission = r.ContactPermission, ConsentRecordedOn = r.ContactPermission ? Now : null, CreatedOn = Now,
            WhatsAppPermission = r.WhatsAppPermission, WhatsAppConsentText = r.WhatsAppPermission ? WhatsAppWording : "",
            OriginalSource = await db.LeadSources.Where(x => x.Id == f.SourceId && x.CompanyId == f.CompanyId).Select(x => x.SourceName).FirstOrDefaultAsync(ct) ?? "Unavailable" };
        db.Add(record);
        var error = await Validate(f, r, false, ct);
        if (error != null)
        {
            record.State = "Rejected"; record.Result = error; await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); throw new WorkspaceException(400, error);
        }
        await Create(f, record, r, null, ct); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        if (record.State != "Accepted") throw new WorkspaceException(400, "The institute cannot process this enquiry yet. Please try later.");
        return new { accepted = true, message = "Your enquiry has been received. The institute will review it." };
    }
    private async Task Create(CaptureForm f, CaptureEvent record, CaptureInput r, Guid? reviewer, CancellationToken ct)
    {
        var owners = await db.LinkCompanyUsers.Where(x => x.CompanyId == f.CompanyId && x.Role == "Owner" && !x.IsDeleted && x.Status == "Active").Select(x => x.UserId).ToListAsync(ct);
        Guid? serviceActor = null;
        foreach (var owner in owners) if ((await access.CheckAccessAsync(f.CompanyId, owner, ["Owner"], ct)).Status == CompanyAccessStatus.Granted) { serviceActor = owner; break; }
        if (serviceActor == null) { record.State = "Rejected"; record.Result = "No active owner is available to authorize capture processing."; return; }
        var rule = Read<AssignmentRule[]>(f.AssignmentJson).FirstOrDefault(x => x.CourseId == r.CourseId)
            ?? Read<AssignmentRule[]>(f.AssignmentJson).FirstOrDefault(x => x.CourseId == null);
        var eligible = new List<Guid>();
        if (rule != null) foreach (var member in rule.Members.Distinct())
            if ((await access.CheckAccessAsync(f.CompanyId, member, ["Owner","Admin","Counsellor","Staff"], ct)).Status == CompanyAccessStatus.Granted) eligible.Add(member);
        Guid? assigned = null;
        if (eligible.Count > 0)
        {
            // Tenant transaction lock serializes this deterministic least-open-work selection.
            var loads = await db.Leads.Where(x => x.CompanyId == f.CompanyId && !x.IsDeleted && x.Status != "Won" && x.Status != "Lost" && x.AssignedToUserId != null && eligible.Contains(x.AssignedToUserId.Value))
                .GroupBy(x => x.AssignedToUserId!.Value).Select(g => new { id = g.Key, count = g.Count() }).ToListAsync(ct);
            assigned = eligible.OrderBy(id => loads.FirstOrDefault(x => x.id == id)?.count ?? 0).ThenBy(x => x).First();
        }
        var canonical = PhoneIdentity.Parse(r.Phone, Identity.Region).Canonical;
        var match = await db.ContactPoints.AnyAsync(x => x.CompanyId == f.CompanyId && x.CanonicalValue == canonical, ct);
        var lead = new Lead { CompanyId = f.CompanyId, LeadName = r.Name, Mobile = r.Phone, Email = r.Email ?? "", CourseId = r.CourseId,
            IntakeId = r.IntakeId, SourceId = record.SourceId, AssignedToUserId = assigned, CreatedBy = reviewer, CreatedOn = Now, Status = "New" };
        await Identity.PrepareNewAsync(lead, new CreateLeadRequest { LeadName = r.Name, Mobile = r.Phone, ContactRelationship = r.Relationship, ApplicantDecision = match ? "Review" : "New" }, serviceActor.Value, "Owner", ct);
        foreach (var audit in db.ApplicantAudits.Local.Where(x => x.ApplicantId == lead.ApplicantId && db.Entry(x).State == EntityState.Added))
        { audit.CreatedBy = reviewer; audit.Reason = "Public capture; new identity or duplicate review, never phone-based identity inference."; }
        foreach (var applicant in db.Applicants.Local.Where(x => x.Id == lead.ApplicantId && db.Entry(x).State == EntityState.Added)) applicant.CreatedBy = reviewer;
        foreach (var link in db.ApplicantContacts.Local.Where(x => x.ApplicantId == lead.ApplicantId && db.Entry(x).State == EntityState.Added)) link.CreatedBy = reviewer;
        // The compatibility service requires an authorized processing identity; public submission is
        // still explicitly audited as public, never a verified human interaction by the owner.
        db.Add(lead); await db.SaveChangesAsync(ct);
        if (r.WhatsAppPermission)
            await CaptureConsentBridge.Apply(db, record, lead, Now, ct);
        else
            record.WhatsAppResult = "Excluded: no effective WhatsApp permission; original consent evidence was not transferred or renewed.";
        record.LeadId = lead.Id; record.AssignedUserId = assigned; record.AssignmentRule = rule?.TeamName ?? "No matching team";
        record.State = "Accepted"; record.Result = (assigned == null ? "Unassigned — no eligible configured team member. " : "Assigned by least open workload. ") + (match ? "Shared contact requires applicant review; no automatic identity merge." : "New applicant created.");
        db.Add(new LeadAssignmentEvent { CompanyId = f.CompanyId, LeadId = lead.Id, AssignedUserId = assigned, CreatedBy = reviewer, Description = "Public form capture: " + record.AssignmentRule + ". " + record.Result });
        db.Add(new CaptureAudit { CompanyId = f.CompanyId, FormId = f.Id, EventId = record.Id, CreatedBy = reviewer, Action = "Accepted public enquiry", Detail = Write(new { lead.Id, assigned, source = record.OriginalSource, record.Campaign, origin = "Public form — self-reported contact permission", needsReview = match }) });
        var recipients = assigned.HasValue ? new[] { assigned.Value } : owners.Distinct().ToArray();
        foreach (var recipient in recipients)
            db.Add(new ReminderJob { CompanyId = f.CompanyId, LeadId = lead.Id, SourceKind = "Capture", SourceId = lead.Id, SourceVersion = lead.ReminderVersion,
                RecipientId = recipient, Purpose = "Arrival", DueAt = Now, Result = assigned.HasValue ? "New public enquiry awaiting contact." : "New unassigned public enquiry needs an owner." });
    }
    public async Task<object> Events(Guid tenant, Guid actor, int page, CancellationToken ct)
    {
        await Owner(tenant, actor, ct);
        if (page < 1 || page > 100000) throw new WorkspaceException(400, "Invalid page.");
        var q = db.CaptureEvents.AsNoTracking().Where(x => x.CompanyId == tenant);
        return new { total = await q.CountAsync(ct), rejected = await q.CountAsync(x => x.State == "Rejected", ct),
            unassigned = await q.CountAsync(x => x.LeadId != null && db.Leads.Any(l => l.Id == x.LeadId && l.CompanyId == tenant && !l.IsDeleted && l.AssignedToUserId == null), ct),
            rows = await q.OrderByDescending(x => x.CreatedOn).ThenBy(x => x.Id).Skip((page - 1) * 20).Take(20).ToListAsync(ct),
            lastReceived = await q.MaxAsync(x => (DateTime?)x.CreatedOn, ct), meta = "Deferred — not connected" };
    }
    public async Task<object> Recover(Guid tenant, Guid actor, Guid eventId, RecoveryInput r, CancellationToken ct)
    {
        await Owner(tenant, actor, ct);
        if (string.IsNullOrWhiteSpace(r.Reason) || r.Reason.Length > 500) throw new WorkspaceException(400, "Explain this recovery decision (up to 500 characters).");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var item = await db.CaptureEvents.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == eventId, ct) ?? throw new WorkspaceException(404, "Event not found.");
        if (item.State == "Accepted" || item.State == "Discarded") return new { item.State, item.LeadId };
        if (item.Version != r.Version) throw new WorkspaceException(409, "Capture event changed. Refresh before recovery.");
        if (r.Action == "Discard") { item.State = "Discarded"; item.Result = r.Reason; }
        else if (r.Action == "Retry" && r.Corrected != null)
        {
            var form = await db.CaptureForms.SingleAsync(x => x.CompanyId == tenant && x.Id == item.FormId, ct);
            var corrected = Clean(r.Corrected) with { EventKey = item.EventKey };
            if (corrected.WhatsAppPermission && !item.WhatsAppPermission) throw new WorkspaceException(400, "An owner cannot supply the applicant's WhatsApp consent. Request a new submission.");
            if (corrected.WhatsAppPermission && PhoneIdentity.Parse(corrected.Phone, Identity.Region).Canonical != PhoneIdentity.Parse(Read<CaptureInput>(item.OriginalJson).Phone, Identity.Region).Canonical)
                throw new WorkspaceException(400, "Consent cannot be transferred to a different recipient. Request a new submission.");
            // Never fabricate consent that the submitter did not give.
            if (!item.ContactPermission || !corrected.ContactPermission) throw new WorkspaceException(400, "Missing contact permission cannot be supplied by an owner. Request a new submission.");
            var error = await Validate(form, corrected, true, ct); if (error != null) throw new WorkspaceException(400, error);
            if (!await db.LeadSources.AnyAsync(x => x.CompanyId == tenant && x.Id == item.SourceId && !x.IsDeleted && x.Status == "Active", ct))
                throw new WorkspaceException(400, "Restore the original source before recovery; attribution cannot be silently replaced.");
            item.EffectiveJson = Payload(corrected); await Create(form, item, corrected, actor, ct);
        }
        else throw new WorkspaceException(400, "Choose Retry with corrected fields or Discard.");
        item.Version++; item.UpdatedBy = actor; item.UpdatedOn = Now;
        db.Add(new CaptureAudit { CompanyId = tenant, FormId = item.FormId, EventId = item.Id, CreatedBy = actor, Action = r.Action, Detail = r.Reason });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { item.State, item.LeadId, item.Version };
    }
}
