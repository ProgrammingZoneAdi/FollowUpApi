using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Capture;

// Called inside the capture transaction and tenant lock; never grants thread access to staff.
public static class CaptureConsentBridge
{
    public static async Task Apply(AppDbContext db, CaptureEvent capture, Lead lead, DateTime now, CancellationToken ct)
    {
        if (!capture.WhatsAppPermission) { capture.WhatsAppResult = "Excluded: no explicit WhatsApp permission; generic contact permission is not sufficient."; return; }
        var phone = await db.ContactPoints.Where(x => x.CompanyId == lead.CompanyId && x.Id == lead.ContactPointId && !x.IsDeleted).Select(x => x.CanonicalValue).SingleAsync(ct);
        if (phone == null) { capture.WhatsAppResult = "Excluded: unresolved recipient."; return; }
        capture.WhatsAppRecipient = phone.TrimStart('+');
        var c = await db.WhatsAppConversations.SingleOrDefaultAsync(x => x.CompanyId == lead.CompanyId && x.Recipient == capture.WhatsAppRecipient, ct);
        if (c == null) { c = new() { CompanyId = lead.CompanyId, Recipient = capture.WhatsAppRecipient }; db.Add(c); }
        // A new enquiry is not permission to erase a recipient-wide or purpose withdrawal.
        if (c.BroadOptOut || await db.WhatsAppConsents.AnyAsync(x => x.CompanyId == lead.CompanyId && x.ConversationId == c.Id && !x.Granted && (x.Purpose == "All" || x.Purpose == "Utility"), ct))
        { capture.WhatsAppResult = "Excluded: previous withdrawal retained; explicit reviewed re-consent required in Inbox."; return; }
        var source = "Public form " + capture.FormId + " v" + capture.FormVersion + "; event " + capture.Id + "; " + capture.WhatsAppConsentText;
        db.Add(new WhatsAppConsent { CompanyId = lead.CompanyId, ConversationId = c.Id, Purpose = "Utility", Granted = true, EvidenceAt = capture.ConsentRecordedOn ?? now, Source = source });
        var account = await db.WhatsAppAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == lead.CompanyId, ct);
        var rule = await db.AutomationRules.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == lead.CompanyId && x.Flow == "Acknowledgement" && x.Enabled && (x.CourseId == null || x.CourseId == lead.CourseId), ct);
        if (account?.Enabled != true || rule == null) { capture.WhatsAppResult = "Consent recorded; acknowledgement excluded: enable the WhatsApp connection and acknowledgement flow."; return; }
        if (rule.Purpose != "Utility") { capture.WhatsAppResult = "Excluded: acknowledgement purpose must be Utility; form did not grant marketing permission."; return; }
        db.Add(new AutomationRun { CompanyId = lead.CompanyId, RuleId = rule.Id, RuleVersion = rule.Version, LeadId = lead.Id,
            SourceId = lead.Id, SourceVersion = 1, Phase = "Acknowledgement", TriggerAt = lead.CreatedOn,
            DueAt = Features.Automations.AutomationManager.AllowedAt(lead.CreatedOn.AddMinutes(rule.DelayMinutes), rule),
            CourseId = lead.CourseId, IntakeId = lead.IntakeId, ConversationId = c.Id, CreatedBy = rule.UpdatedBy ?? rule.CreatedBy });
        capture.WhatsAppResult = "Acknowledgement scheduled; provider, consent, template and recipient eligibility rechecked before dispatch. Not delivered.";
    }
}
