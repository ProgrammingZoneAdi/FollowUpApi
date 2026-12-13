using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.WhatsApp;

public sealed record AccountSetup(long Version, string WabaId, string PhoneId, string GraphVersion, string Token, string AppSecret, string VerifyToken, bool Enabled, bool TestMode, string TestRecipients, int DailyLimit);
public sealed record ConversationChange(long Version, Guid? OwnerId, string Note);
public sealed record ConsentChange(long Version, string Purpose, bool Granted, string Source, DateTimeOffset EvidenceAt);
public sealed record MessageDraft(Guid RequestKey, Guid? LeadId, string Body, string Purpose, string Template, string Language);
public sealed record MessageShare(long Version, Guid? LeadId, string Reason);

public sealed class WhatsAppManager(AppDbContext db, ICompanyAccessService access, IConfiguration config, CloudSecrets secrets, IWhatsAppCloud cloud)
{
    public static void Require(bool ok, string message, int status = 400) { if (!ok) throw new WorkspaceException(status, message); }
    public Task Lock(Guid tenant, CancellationToken ct) => new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
    public async Task<string> Role(Guid tenant, Guid actor, CancellationToken ct)
    {
        var result = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin", "Counsellor", "Staff"], ct);
        Require(result.Status == CompanyAccessStatus.Granted, "WhatsApp access denied.", 403);
        return result.Role!;
    }
    public static bool Manager(string role) => role is "Owner" or "Admin";
    public static string Phone(string raw)
    {
        var s = raw.Trim().TrimStart('+');
        Require(Regex.IsMatch(s, "^[1-9][0-9]{7,14}$"), "Use an international number with country code, without spaces.");
        return s;
    }
    private void Audit(Guid tenant, Guid? conversation, Guid? actor, string kind, string detail)
        => db.WhatsAppEvents.Add(new() { CompanyId = tenant, ConversationId = conversation, CreatedBy = actor, Kind = kind, Detail = detail, EventKey = Guid.NewGuid().ToString("N") });
    public IQueryable<WhatsAppMessage> Visible(Guid tenant, Guid actor, bool manager)
        => db.WhatsAppMessages.Where(x => x.CompanyId == tenant && (manager || (x.LeadId != null && x.Kind != "Attachment" && db.Leads.Any(l => l.CompanyId == tenant && l.Id == x.LeadId && !l.IsDeleted && l.AssignedToUserId == actor))));
    public async Task<object> Health(Guid tenant, Guid actor, CancellationToken ct)
    {
        var role = await Role(tenant, actor, ct);
        var a = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant, ct);
        return new { manager = Manager(role), owner = role == "Owner", version = a?.Version ?? 0, enabled = a?.Enabled ?? false,
            accountId = role == "Owner" ? a?.Id : null, wabaId = role == "Owner" ? a?.WabaId : null, phoneId = role == "Owner" ? a?.PhoneId : null,
            graphVersion = role == "Owner" ? a?.GraphVersion : null, testRecipients = role == "Owner" ? a?.TestRecipients : null,
            testMode = a?.TestMode ?? true, health = a?.Health ?? "Not connected. Institute owner must configure the official Cloud API.", syncedAt = a?.SyncedAt,
            dailyLimit = a?.DailyLimit ?? 25, templates = a == null ? JsonSerializer.SerializeToElement(Array.Empty<object>()) : JsonSerializer.Deserialize<JsonElement>(a.TemplatesJson) };
    }
    public async Task<object> Setup(Guid tenant, Guid actor, AccountSetup r, CancellationToken ct)
    {
        Require(await Role(tenant, actor, ct) == "Owner", "Only the owner can configure WhatsApp credentials.", 403);
        Require(Regex.IsMatch(r.WabaId, "^[0-9]{5,30}$") && Regex.IsMatch(r.PhoneId, "^[0-9]{5,30}$") && Regex.IsMatch(r.GraphVersion, "^v[0-9]{2}\\.0$"), "Enter valid Meta account, phone IDs and an explicit supported Graph API version.");
        Require(r.DailyLimit is >= 1 and <= 1000, "Daily message cap must be 1–1000.");
        var allow = string.Join(',', r.TestRecipients.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Phone).Distinct());
        Require(!r.TestMode || !r.Enabled || allow.Length > 0, "Add authorized test recipients before enabling test sends.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var a = await db.WhatsAppAccounts.SingleOrDefaultAsync(x => x.CompanyId == tenant, ct);
        Require((a?.Version ?? 0) == r.Version, "Settings changed. Refresh before saving.", 409);
        Require(a == null || (a.WabaId == r.WabaId && a.PhoneId == r.PhoneId), "Account rebinding requires an explicit history migration; existing identities cannot be replaced.", 409);
        if (a == null) { a = new() { CompanyId = tenant }; db.Add(a); }
        if (!string.IsNullOrWhiteSpace(r.Token))
        {
            Require(r.Token.Length >= 20 && r.AppSecret.Length >= 16 && r.VerifyToken.Length >= 16, "Token, app secret and verification token are required (secrets at least 16 characters).");
            a.ProtectedCredentials = secrets.Protect(tenant, new(r.Token, r.AppSecret, r.VerifyToken));
        }
        Require(a.ProtectedCredentials.Length > 0, "Credentials required.");
        a.WabaId = r.WabaId; a.PhoneId = r.PhoneId; a.GraphVersion = r.GraphVersion; a.TestMode = r.TestMode;
        a.TestRecipients = allow; a.DailyLimit = r.DailyLimit; a.Enabled = r.Enabled; a.Version++; a.SyncedAt = null;
        a.Health = "Credentials saved; sync account/templates before sending. Delivery is not yet verified.";
        Audit(tenant, null, actor, "Setup", "Connection settings changed; secrets excluded.");
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Health(tenant, actor, ct);
    }
    public async Task<object> Sync(Guid tenant, Guid actor, CancellationToken ct)
    {
        Require(await Role(tenant, actor, ct) == "Owner", "Only the owner can sync the connection.", 403);
        var a = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant, ct) ?? throw new WorkspaceException(409, "Configure WhatsApp first.");
        var templates = await cloud.Sync(a, ct); // Never call Meta while holding a database transaction.
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var current = await db.WhatsAppAccounts.SingleAsync(x => x.Id == a.Id, ct);
        Require(current.Version == a.Version, "Settings changed during sync. Retry.", 409);
        current.TemplatesJson = templates; current.SyncedAt = DateTime.UtcNow; current.Health = "Account binding and templates checked; actual delivery requires an authorized recipient test."; current.Version++;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return await Health(tenant, actor, ct);
    }
    public async Task<object> List(Guid tenant, Guid actor, int page, CancellationToken ct)
    {
        var manager = Manager(await Role(tenant, actor, ct)); page = Math.Max(1, page);
        var q = db.WhatsAppConversations.AsNoTracking().Where(x => x.CompanyId == tenant && (manager || Visible(tenant, actor, false).Any(m => m.ConversationId == x.Id)));
        // No unscoped last-message, search, attachment or notification preview.
        return new { page, total = await q.CountAsync(ct), rows = await q.OrderByDescending(x => x.CreatedOn).Skip((page - 1) * 20).Take(20)
            .Select(x => new { x.Id, x.Recipient, x.OwnerId, x.BroadOptOut, x.Version }).ToListAsync(ct), manager };
    }

    public async Task<object> Members(Guid tenant, Guid actor, CancellationToken ct)
    {
        Require(Manager(await Role(tenant, actor, ct)), "Manager access required.", 403);
        return await (from link in db.LinkCompanyUsers join user in db.AppUsers on link.UserId equals user.Id
            where link.CompanyId == tenant && !link.IsDeleted && !user.IsDeleted && link.Status == "Active" && user.Status == "Active"
            select new { user.Id, user.Name, link.Role }).ToListAsync(ct);
    }
    public async Task<WhatsAppConversation> Conversation(Guid tenant, Guid actor, Guid id, CancellationToken ct)
    {
        var manager = Manager(await Role(tenant, actor, ct));
        return await db.WhatsAppConversations.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == id && (manager || Visible(tenant, actor, false).Any(m => m.ConversationId == id)), ct)
            ?? throw new WorkspaceException(404, "Conversation not found.");
    }
    public async Task<object> Thread(Guid tenant, Guid actor, Guid id, int page, CancellationToken ct)
    {
        var c = await Conversation(tenant, actor, id, ct); var manager = Manager(await Role(tenant, actor, ct));
        page = Math.Max(1, page); var q = Visible(tenant, actor, manager).Where(x => x.ConversationId == id);
        var actorIds = await q.Where(x => x.CreatedBy != null).Select(x => x.CreatedBy!.Value).Distinct().ToListAsync(ct);
        if (manager) actorIds.AddRange(await db.WhatsAppEvents.Where(x => x.CompanyId == tenant && x.ConversationId == id && x.CreatedBy != null).Select(x => x.CreatedBy!.Value).Distinct().ToListAsync(ct));
        var actors = await db.AppUsers.Where(x => actorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var contacts = db.ApplicantContacts.Where(x => x.CompanyId == tenant && x.ContactPoint.CanonicalValue == "+" + c.Recipient).Select(x => x.ApplicantId);
        var leads = await db.Leads.Where(x => x.CompanyId == tenant && !x.IsDeleted && contacts.Contains(x.ApplicantId!.Value) && (manager || x.AssignedToUserId == actor)).Select(x => new { x.Id, x.LeadName }).Take(100).ToListAsync(ct);
        return new { conversation = new { c.Id, c.Recipient, c.OwnerId, c.BroadOptOut, c.Version, windowOpen = manager && c.LastInboundAt > DateTime.UtcNow.AddHours(-24) }, manager, leads, actors,
            total = await q.CountAsync(ct), page, rows = await q.AsNoTracking().OrderByDescending(x => x.OccurredAt).ThenBy(x => x.Id).Skip((page - 1) * 40).Take(40).ToListAsync(ct),
            audit = manager ? await db.WhatsAppEvents.AsNoTracking().Where(x => x.CompanyId == tenant && x.ConversationId == id && x.Kind != "Callback").OrderByDescending(x => x.CreatedOn).Take(40).ToListAsync(ct) : [] };
    }
    public async Task<object> Open(Guid tenant, Guid actor, string recipient, CancellationToken ct)
    {
        Require(Manager(await Role(tenant, actor, ct)), "Only managers can start recipient triage.", 403); recipient = Phone(recipient);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var c = await db.WhatsAppConversations.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Recipient == recipient, ct);
        if (c == null) { c = new() { CompanyId = tenant, Recipient = recipient }; db.Add(c); await db.SaveChangesAsync(ct); }
        await tx.CommitAsync(ct); return new { c.Id };
    }
    public async Task<object> Change(Guid tenant, Guid actor, Guid id, ConversationChange r, CancellationToken ct)
    {
        Require(Manager(await Role(tenant, actor, ct)), "Only managers can hand off or add triage notes.", 403);
        Require(r.Note.Trim().Length is > 0 and <= 2000, "A note/reason is required (up to 2000 characters).");
        if (r.OwnerId.HasValue) _ = await Role(tenant, r.OwnerId.Value, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var c = await Conversation(tenant, actor, id, ct); Require(c.Version == r.Version, "Conversation changed. Refresh.", 409);
        c.OwnerId = r.OwnerId; c.Version++; Audit(tenant, id, actor, "Handoff/note", r.Note.Trim());
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { c.Version };
    }
    public async Task<object> Consent(Guid tenant, Guid actor, Guid id, ConsentChange r, CancellationToken ct)
    {
        Require(Manager(await Role(tenant, actor, ct)), "Managers record consent evidence.", 403);
        Require(r.Purpose is "All" or "Service" or "Utility" or "Marketing", "Unknown consent scope.");
        Require(r.Source.Trim().Length is > 0 and <= 1000 && r.EvidenceAt <= DateTimeOffset.UtcNow && r.EvidenceAt > DateTimeOffset.UtcNow.AddYears(-10), "Add evidence/source and a valid past consent time.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var c = await Conversation(tenant, actor, id, ct); Require(c.Version == r.Version, "Consent changed. Refresh.", 409);
        if (r.Granted)
        {
            var withdrawnAt = await db.WhatsAppConsents.Where(x => x.CompanyId == tenant && x.ConversationId == id && !x.Granted && (x.Purpose == r.Purpose || x.Purpose == "All" || r.Purpose == "All"))
                .MaxAsync(x => (DateTime?)x.EvidenceAt, ct);
            Require(withdrawnAt == null || r.EvidenceAt.UtcDateTime > withdrawnAt, "Renewed consent evidence must be later than the withdrawal.", 409);
        }
        if (r.Purpose == "All") c.BroadOptOut = !r.Granted; c.Version++;
        db.WhatsAppConsents.Add(new() { CompanyId = tenant, ConversationId = id, CreatedBy = actor, Purpose = r.Purpose, Granted = r.Granted, Source = r.Source.Trim(), EvidenceAt = r.EvidenceAt.UtcDateTime });
        if (!r.Granted) foreach (var m in await db.WhatsAppMessages.Where(x => x.CompanyId == tenant && x.ConversationId == id && x.State == "Queued" && (r.Purpose == "All" || x.Purpose == r.Purpose)).ToListAsync(ct)) { m.State = "Suppressed"; m.Result = "Recipient withdrew consent."; m.Version++; }
        Audit(tenant, id, actor, "Consent", (r.Granted ? "Granted " : "Withdrawn ") + r.Purpose + ": " + r.Source.Trim());
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { c.Version };
    }
    public async Task<bool> HasConsent(WhatsAppConversation c, string purpose, CancellationToken ct)
    {
        if (c.BroadOptOut) return false;
        var row = await db.WhatsAppConsents.Where(x => x.CompanyId == c.CompanyId && x.ConversationId == c.Id && (x.Purpose == purpose || x.Purpose == "All")).OrderByDescending(x => x.CreatedOn).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
        return row?.Granted == true;
    }
    public async Task CheckLead(Guid tenant, Guid actor, WhatsAppConversation c, Guid? lead, bool manager, CancellationToken ct)
    {
        if (!lead.HasValue) { Require(manager, "Select an authorized enquiry.", 403); return; }
        Require(await db.Leads.AnyAsync(l => l.CompanyId == tenant && l.Id == lead && !l.IsDeleted && (manager || l.AssignedToUserId == actor)
            && db.ApplicantContacts.Any(ac => ac.CompanyId == tenant && ac.ApplicantId == l.ApplicantId && ac.ContactPoint.CanonicalValue == "+" + c.Recipient), ct), "Enquiry/contact access denied.", 403);
    }
    public static bool Approved(WhatsAppAccount a, WhatsAppMessage m)
    {
        using var doc = JsonDocument.Parse(a.TemplatesJson);
        return doc.RootElement.EnumerateArray().Any(t => t.GetProperty("name").GetString() == m.Template && t.GetProperty("language").GetString() == m.Language && t.GetProperty("status").GetString() == "APPROVED"
            && string.Equals(t.GetProperty("category").GetString(), m.Purpose, StringComparison.OrdinalIgnoreCase)
            && t.GetProperty("components").EnumerateArray().All(c => c.GetProperty("type").GetString() is "BODY" or "FOOTER" || (c.GetProperty("type").GetString() == "HEADER" && c.TryGetProperty("format", out var format) && format.GetString() == "TEXT"))
            && !t.GetRawText().Contains("{{", StringComparison.Ordinal));
    }
    public async Task Eligible(WhatsAppAccount a, WhatsAppConversation c, WhatsAppMessage m, CancellationToken ct)
    {
        Require(a.Enabled && a.SyncedAt > DateTime.UtcNow.AddHours(-24), "Connection disabled or template sync expired. Ask owner to sync.", 409);
        Require(!a.TestMode || a.TestRecipients.Split(',').Contains(c.Recipient), "Recipient is not on the authorized test list.", 409);
        Require(await HasConsent(c, m.Purpose, ct), "Recipient consent is missing or withdrawn.", 409);
        if (m.Kind == "Template") Require(Approved(a, m), "Select a currently approved matching-purpose template with no dynamic parameters. Sync templates first.", 409);
        else Require(m.Purpose == "Service" && c.LastInboundAt > DateTime.UtcNow.AddHours(-24), "The 24-hour reply window is closed. Use an approved template.", 409);
    }
    public async Task<object> Queue(Guid tenant, Guid actor, Guid id, MessageDraft r, CancellationToken ct)
    {
        var manager = Manager(await Role(tenant, actor, ct));
        Require(r.RequestKey != Guid.Empty && r.Body.Length <= 4096 && r.Purpose is "Service" or "Utility" or "Marketing", "Invalid message or request identity.");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { id, actor, r }))));
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var c = await Conversation(tenant, actor, id, ct); await CheckLead(tenant, actor, c, r.LeadId, manager, ct);
        Require(manager || c.OwnerId == actor, "Ask a manager to hand off this conversation before replying.", 403);
        var old = await db.WhatsAppMessages.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.RequestKey == r.RequestKey, ct);
        if (old != null) { Require(old.RequestHash == hash, "Request identity already used for different content.", 409); return new { old.Id, old.State }; }
        var a = await db.WhatsAppAccounts.SingleOrDefaultAsync(x => x.CompanyId == tenant, ct) ?? throw new WorkspaceException(409, "WhatsApp is not connected.");
        var m = new WhatsAppMessage { CompanyId = tenant, ConversationId = id, LeadId = r.LeadId, CreatedBy = actor, RequestKey = r.RequestKey, RequestHash = hash, Direction = "Outgoing", Kind = string.IsNullOrWhiteSpace(r.Template) ? "Text" : "Template", Body = r.Body.Trim(), Purpose = r.Purpose, Template = r.Template, Language = r.Language, State = "Queued" };
        Require(m.Kind == "Template" || m.Body.Length > 0, "Write a reply."); await Eligible(a, c, m, ct);
        Require(await db.WhatsAppMessages.CountAsync(x => x.CompanyId == tenant && x.Direction == "Outgoing" && x.CreatedOn >= DateTime.UtcNow.Date && x.State != "Suppressed", ct) < a.DailyLimit, "Daily message cap reached.", 409);
        db.Add(m); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { m.Id, m.State };
    }
    public async Task<object> Share(Guid tenant, Guid actor, Guid message, MessageShare r, CancellationToken ct)
    {
        Require(Manager(await Role(tenant, actor, ct)), "Only managers can explicitly share message context.", 403);
        Require(r.Reason.Trim().Length is > 0 and <= 1000, "Explain why this message belongs to the enquiry.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        var m = await db.WhatsAppMessages.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == message, ct) ?? throw new WorkspaceException(404, "Message not found.");
        Require(m.Version == r.Version && m.Kind != "Attachment", "Message changed or attachment sharing is unavailable.", 409);
        var c = await Conversation(tenant, actor, m.ConversationId, ct); await CheckLead(tenant, actor, c, r.LeadId, true, ct);
        m.LeadId = r.LeadId; m.Version++; Audit(tenant, c.Id, actor, "Context", "Message " + m.Id + " enquiry " + r.LeadId + ": " + r.Reason.Trim());
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { m.Version };
    }
}
