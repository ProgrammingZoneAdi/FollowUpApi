using System.Data;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Leads;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Domain.Managers;

public sealed class ApplicantRuleException(string message) : Exception(message);

// All identity/contact writes use this compatibility boundary inside the caller's transaction.
public sealed class ApplicantCompatibility(AppDbContext db, IConfiguration configuration)
{
    public string Region => PhoneIdentity.DefaultRegion(configuration);
    public static bool Manager(string? role) => string.Equals(role, "Owner", StringComparison.OrdinalIgnoreCase) || string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase);
    public IQueryable<Lead> Visible(Guid companyId, Guid actor, string? role) => db.Leads.Where(x =>
        x.CompanyId == companyId && !x.IsDeleted && (Manager(role) || x.AssignedToUserId == actor));

    public Task LockAsync(Guid companyId, CancellationToken ct) => db.Database.ExecuteSqlInterpolatedAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({companyId.ToString()}, 0))", ct);

    private async Task<ContactPoint> ContactAsync(Guid companyId, PhoneIdentity phone, Guid? actor, CancellationToken ct)
    {
        ContactPoint? contact = null;
        if (phone.Canonical != null)
        {
            contact = db.ContactPoints.Local.FirstOrDefault(x => x.CompanyId == companyId && x.CanonicalValue == phone.Canonical)
                ?? await db.ContactPoints.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.CanonicalValue == phone.Canonical, ct);
        }
        if (contact != null) return contact;
        contact = new ContactPoint { CompanyId = companyId, RawValue = phone.Raw, CanonicalValue = phone.Canonical,
            DefaultRegion = phone.Region, CreatedBy = actor };
        db.ContactPoints.Add(contact);
        return contact;
    }

    public void Audit(Applicant applicant, Guid? actor, string action, string reason, object mapping) =>
        db.ApplicantAudits.Add(new ApplicantAudit { CompanyId = applicant.CompanyId, ApplicantId = applicant.Id,
            CreatedBy = actor, Action = action, Reason = reason, MappingJson = JsonSerializer.Serialize(mapping) });

    public async Task EnsureLegacyAsync(Lead lead, CancellationToken ct)
    {
        if (lead.ApplicantId != null) return;
        var applicant = await db.Applicants.SingleOrDefaultAsync(x => x.CompanyId == lead.CompanyId && x.LegacyLeadId == lead.Id, ct);
        var phone = PhoneIdentity.Parse(lead.Mobile, Region);
        if (applicant == null)
        {
            applicant = new Applicant { CompanyId = lead.CompanyId, LegacyLeadId = lead.Id, Name = lead.LeadName,
                CreatedBy = lead.CreatedBy, NeedsReview = phone.Canonical == null };
            db.Applicants.Add(applicant);
        }
        var contact = await ContactAsync(lead.CompanyId, phone, lead.CreatedBy, ct);
        if (!await db.ApplicantContacts.AnyAsync(x => x.CompanyId == lead.CompanyId && x.ApplicantId == applicant.Id && x.ContactPointId == contact.Id, ct))
            db.ApplicantContacts.Add(new ApplicantContact { CompanyId = lead.CompanyId, ApplicantId = applicant.Id,
                ContactPointId = contact.Id, RawValue = lead.Mobile, Relationship = "Unknown", CreatedBy = lead.CreatedBy });
        lead.ApplicantId = applicant.Id;
        lead.ContactPointId = contact.Id;
        Audit(applicant, null, "LegacyBackfill", "One applicant per legacy enquiry; no identity inference.", new { lead_id = lead.Id, contact_id = contact.Id });
    }

    public async Task PrepareNewAsync(Lead lead, CreateLeadRequest request, Guid actor, string? role, CancellationToken ct)
    {
        var phone = PhoneIdentity.Parse(request.Mobile, Region);
        if (phone.Canonical == null) throw new ApplicantRuleException("Enter a valid phone number, including country code for a number outside the default region.");
        var relationship = request.ContactRelationship ?? "Self";
        if (relationship is not ("Self" or "Parent" or "Guardian")) throw new ApplicantRuleException("Choose Self, Parent or Guardian as the contact relationship.");
        var decision = request.ApplicantDecision ?? "New";
        if (decision is not ("New" or "SameApplicant" or "DifferentApplicant" or "Review")) throw new ApplicantRuleException("Choose an applicant decision.");
        Applicant applicant;
        if (decision == "SameApplicant")
        {
            if (request.ApplicantId == null) throw new ApplicantRuleException("Select the existing applicant explicitly.");
            var allowed = Visible(lead.CompanyId, actor, role);
            applicant = await db.Applicants.SingleOrDefaultAsync(x => x.CompanyId == lead.CompanyId && x.Id == request.ApplicantId
                && x.MergedIntoId == null && allowed.Any(l => l.ApplicantId == x.Id), ct)
                ?? throw new ApplicantRuleException("Applicant unavailable. Reload permitted matches.");
            if (!await allowed.AnyAsync(x => x.ApplicantId == applicant.Id && x.ContactPoint != null && x.ContactPoint.CanonicalValue == phone.Canonical, ct))
                throw new ApplicantRuleException("Use a contact from a permitted enquiry for this applicant; shared contact changes need administrator review.");
            if (request.ApplicantVersion == null || request.ApplicantVersion != applicant.Version)
                throw new ApplicantRuleException("Applicant changed. Reload matches before creating another enquiry.");
            applicant.Version++;
            applicant.UpdatedOn = DateTime.UtcNow;
            applicant.UpdatedBy = actor;
            // Re-enquiry never renames an existing student based on form input.
            lead.LeadName = applicant.Name;
        }
        else
        {
            if (request.ApplicantId != null) throw new ApplicantRuleException("Applicant ID is only valid for the SameApplicant action.");
            var hasVisibleMatch = await Visible(lead.CompanyId, actor, role).AnyAsync(x => x.ContactPoint != null && x.ContactPoint.CanonicalValue == phone.Canonical, ct);
            if (hasVisibleMatch && decision == "New") throw new ApplicantRuleException("Possible matches exist. Choose same applicant, different applicant sharing this number, or duplicate review.");
            applicant = new Applicant { CompanyId = lead.CompanyId, Name = lead.LeadName, NeedsReview = decision == "Review", CreatedBy = actor };
            db.Applicants.Add(applicant);
        }
        var contact = await ContactAsync(lead.CompanyId, phone, actor, ct);
        if (!await db.ApplicantContacts.AnyAsync(x => x.CompanyId == lead.CompanyId && x.ApplicantId == applicant.Id && x.ContactPointId == contact.Id, ct))
            db.ApplicantContacts.Add(new ApplicantContact { CompanyId = lead.CompanyId, ApplicantId = applicant.Id,
                ContactPointId = contact.Id, Relationship = relationship, RawValue = request.Mobile, CreatedBy = actor });
        lead.ApplicantId = applicant.Id;
        lead.ContactPointId = contact.Id;
        Audit(applicant, actor, decision, "Explicit enquiry creation decision.", new { lead_id = lead.Id, contact_id = contact.Id, relationship });
    }

    public async Task PrepareUpdateAsync(Lead lead, string name, string rawPhone, Guid actor, CancellationToken ct)
    {
        await EnsureLegacyAsync(lead, ct);
        var applicant = db.Applicants.Local.FirstOrDefault(x => x.Id == lead.ApplicantId)
            ?? await db.Applicants.SingleAsync(x => x.CompanyId == lead.CompanyId && x.Id == lead.ApplicantId, ct);
        if (applicant.MergedIntoId != null) throw new ApplicantRuleException("Applicant was merged. Reload the enquiry.");
        var existingPhone = db.ContactPoints.Local.FirstOrDefault(x => x.Id == lead.ContactPointId)
            ?? await db.ContactPoints.SingleAsync(x => x.CompanyId == lead.CompanyId && x.Id == lead.ContactPointId, ct);
        var phone = PhoneIdentity.Parse(rawPhone, existingPhone.DefaultRegion);
        var phoneChanged = phone.Canonical != existingPhone.CanonicalValue || (phone.Canonical == null && rawPhone != lead.Mobile);
        var nameChanged = name != lead.LeadName;
        if (phoneChanged || nameChanged)
        {
            var sharedApplicant = await db.Leads.AnyAsync(x => x.CompanyId == lead.CompanyId && x.ApplicantId == applicant.Id && x.Id != lead.Id, ct);
            var sharedContact = await db.ApplicantContacts.AnyAsync(x => x.CompanyId == lead.CompanyId && x.ContactPointId == existingPhone.Id && x.ApplicantId != applicant.Id, ct);
            if (sharedApplicant || (phoneChanged && sharedContact))
                throw new ApplicantRuleException("This identity/contact is shared. Use the scoped applicant/contact action; an enquiry edit cannot change other students or enquiries silently.");
            if (phoneChanged)
            {
                if (phone.Canonical == null) throw new ApplicantRuleException("Enter a valid phone number to replace the current contact.");
                var contact = await ContactAsync(lead.CompanyId, phone, actor, ct);
                if (!await db.ApplicantContacts.AnyAsync(x => x.CompanyId == lead.CompanyId && x.ApplicantId == applicant.Id && x.ContactPointId == contact.Id, ct))
                    db.ApplicantContacts.Add(new ApplicantContact { CompanyId = lead.CompanyId, ApplicantId = applicant.Id,
                        ContactPointId = contact.Id, Relationship = "Unknown", RawValue = rawPhone, CreatedBy = actor });
                lead.ContactPointId = contact.Id;
            }
            var oldName = applicant.Name;
            if (nameChanged) applicant.Name = name;
            applicant.Version++; applicant.UpdatedOn = DateTime.UtcNow; applicant.UpdatedBy = actor;
            Audit(applicant, actor, "LegacyEdit", "Unshared identity edited through legacy enquiry route.", new { lead_id = lead.Id, old_name = oldName, new_name = name, old_contact_id = existingPhone.Id, new_contact_id = lead.ContactPointId });
        }
    }

    public async Task<object> BackfillAsync(int batchSize, CancellationToken ct)
    {
        if (batchSize is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(batchSize));
        var beforeLeads = await db.Leads.LongCountAsync(ct);
        var beforeFollowUps = await db.LeadFollowUps.LongCountAsync(ct);
        var beforeHistory = await db.LeadStatusHistories.LongCountAsync(ct);
        var processed = 0;
        while (true)
        {
            var ids = await db.Leads.AsNoTracking().Where(x => x.ApplicantId == null).OrderBy(x => x.Id).Select(x => new { x.Id, x.CompanyId }).Take(batchSize).ToListAsync(ct);
            if (ids.Count == 0) break;
            foreach (var group in ids.GroupBy(x => x.CompanyId))
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
                await LockAsync(group.Key, ct);
                var selected = group.Select(x => x.Id).ToArray();
                var leads = await db.Leads.Where(x => x.CompanyId == group.Key && selected.Contains(x.Id) && x.ApplicantId == null).ToListAsync(ct);
                foreach (var lead in leads) { await EnsureLegacyAsync(lead, ct); processed++; }
                await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); db.ChangeTracker.Clear();
            }
        }
        var afterLeads = await db.Leads.LongCountAsync(ct);
        var afterFollowUps = await db.LeadFollowUps.LongCountAsync(ct);
        var afterHistory = await db.LeadStatusHistories.LongCountAsync(ct);
        return new { processed, pending = await db.Leads.LongCountAsync(x => x.ApplicantId == null, ct),
            legacy_mappings = await db.Applicants.LongCountAsync(x => x.LegacyLeadId != null, ct),
            unresolved_contacts = await db.ContactPoints.LongCountAsync(x => x.CanonicalValue == null, ct),
            before_leads = beforeLeads, after_leads = afterLeads, before_followups = beforeFollowUps, after_followups = afterFollowUps,
            before_history = beforeHistory, after_history = afterHistory,
            counts_reconcile = beforeLeads == afterLeads && beforeFollowUps == afterFollowUps && beforeHistory == afterHistory };
    }
}
