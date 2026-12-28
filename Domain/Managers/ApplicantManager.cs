using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Features.Leads;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Domain.Managers;

public sealed class ApplicantManager(AppDbContext db, ICompanyAccessService access, IConfiguration configuration)
{
    private readonly ApplicantCompatibility compatibility = new(db, configuration);
    private static bool ReasonValid(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= 500;

    public async Task<ServiceResult<object>> RepairAdmissionIdentityAsync(Guid companyId, Guid admissionId, Guid actor, long version, string reason, CancellationToken ct)
    {
        if (!await access.HasCapabilityAsync(companyId, actor, "contacts.merge", ct)) return ServiceResult<object>.Forbidden("Merge review permission required.");
        if (!ReasonValid(reason)) return ServiceResult<object>.ValidationError("A review reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await compatibility.LockAsync(companyId, ct);
        var admission = await db.Admissions.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == admissionId, ct);
        if (admission == null) return ServiceResult<object>.NotFound("Admission not found.");
        if (admission.Version != version) return ServiceResult<object>.Conflict("Admission changed; reload before repair.");
        var lead = await db.Leads.SingleAsync(x => x.CompanyId == companyId && x.Id == admission.LeadId, ct);
        var seen = new HashSet<Guid>(); var current = admission.ApplicantId;
        while (seen.Add(current))
        {
            var person = await db.Applicants.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == current, ct);
            if (person == null || person.IsDeleted) return ServiceResult<object>.Conflict("Identity mapping requires manual review; no change made.");
            if (person.MergedIntoId == null) break;
            current = person.MergedIntoId.Value;
        }
        if (current != lead.ApplicantId || current == admission.ApplicantId)
            return ServiceResult<object>.Conflict("No unambiguous completed same-person mapping to repair.");
        var canonical = await db.Applicants.SingleAsync(x => x.CompanyId == companyId && x.Id == current, ct);
        if (canonical.MergedIntoId != null) return ServiceResult<object>.Conflict("Cyclic mapping requires manual review.");
        var before = System.Text.Json.JsonSerializer.Serialize(admission);
        admission.OriginalApplicantId ??= admission.ApplicantId; admission.ApplicantId = current; admission.Version++;
        admission.UpdatedBy = actor; admission.UpdatedOn = DateTime.UtcNow;
        db.EducationEvents.Add(new EducationEvent { CompanyId = companyId, LeadId = lead.Id, EntityId = admission.Id,
            Kind = "AdmissionIdentityRepair", Version = admission.Version, CreatedBy = actor, RequestKey = Guid.NewGuid(),
            Description = "Reviewed historical merge mapping; no money changed: " + reason.Trim(), BeforeJson = before,
            AfterJson = System.Text.Json.JsonSerializer.Serialize(admission) });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return ServiceResult<object>.Ok(new { admission.Id, admission.Version }, "Current identity repaired; original commitment and ledger retained.");
    }

    public async Task<ServiceResult<object>> MatchesAsync(Guid companyId, Guid actor, string? raw, CancellationToken ct)
    {
        var permission = await access.CheckAccessAsync(companyId, actor, [], ct);
        if (permission.Status != CompanyAccessStatus.Granted) return ServiceResult<object>.Forbidden("Workspace access denied.");
        var phone = PhoneIdentity.Parse(raw, compatibility.Region);
        if (phone.Canonical == null) return ServiceResult<object>.Ok(new { default_region = phone.Region, valid = false, matches = Array.Empty<object>(), message = "Number needs review; enter a valid number before creating a new enquiry." });
        var rows = await compatibility.Visible(companyId, actor, permission.Role)
            .Where(x => x.ContactPoint != null && x.ContactPoint.CanonicalValue == phone.Canonical && x.Applicant != null && x.Applicant.MergedIntoId == null)
            .OrderByDescending(x => x.CreatedOn).Take(51)
            .Select(x => new { applicant_id = x.ApplicantId, applicant_name = x.Applicant!.Name, applicant_version = x.Applicant.Version,
                lead_id = x.Id, enquiry_name = x.LeadName, course_name = x.Course != null ? x.Course.CourseName : null, status = x.Status }).ToListAsync(ct);
        // Never return total contact membership, hidden applicant IDs, or existence hints from unassigned records.
        return ServiceResult<object>.Ok(new { default_region = phone.Region, valid = true, canonical = phone.Canonical,
            matches = rows.Take(50), more_permitted_results = rows.Count > 50 });
    }

    public async Task<ServiceResult<object>> DetailAsync(Guid companyId, Guid leadId, Guid actor, CancellationToken ct)
    {
        var permission = await access.CheckAccessAsync(companyId, actor, [], ct);
        if (permission.Status != CompanyAccessStatus.Granted) return ServiceResult<object>.Forbidden("Workspace access denied.");
        var lead = await compatibility.Visible(companyId, actor, permission.Role).AsNoTracking()
            .Include(x => x.Applicant).Include(x => x.ContactPoint).SingleOrDefaultAsync(x => x.Id == leadId, ct);
        if (lead == null) return ServiceResult<object>.NotFound("Enquiry not found.");
        if (lead.Applicant == null || lead.ContactPoint == null)
            return ServiceResult<object>.Ok(new { setup_required = true, message = "Applicant backfill is pending. Existing enquiry/history remain available." });
        var applicant = lead.Applicant;
        var contact = lead.ContactPoint;
        var relationship = await db.ApplicantContacts.Where(x => x.CompanyId == companyId && x.ApplicantId == applicant.Id && x.ContactPointId == contact.Id)
            .Select(x => new { relationship = x.Relationship, raw_value = x.RawValue }).SingleOrDefaultAsync(ct);
        var related = await compatibility.Visible(companyId, actor, permission.Role).Where(x => x.ApplicantId == applicant.Id)
            .OrderByDescending(x => x.CreatedOn).Take(101).Select(x => new { lead_id = x.Id, enquiry_name = x.LeadName,
                course_name = x.Course != null ? x.Course.CourseName : null, status = x.Status }).ToListAsync(ct);
        var canEdit = Capabilities.Allows(permission.Role, "contacts.edit");
        return ServiceResult<object>.Ok(new { setup_required = false,
            applicant = new { applicant_id = applicant.Id, name = applicant.Name, version = applicant.Version, needs_review = applicant.NeedsReview },
            contact = new { contact_id = contact.Id, raw = relationship?.raw_value ?? contact.RawValue,
                current_raw = contact.RawValue, canonical = contact.CanonicalValue, default_region = contact.DefaultRegion,
                relationship = relationship?.relationship ?? "Unknown", version = contact.Version,
                affected_applicants = canEdit ? (int?)await db.ApplicantContacts.CountAsync(x => x.CompanyId == companyId && x.ContactPointId == contact.Id, ct) : null },
            related_enquiries = related.Take(100), more_permitted_results = related.Count > 100,
            can_edit_contact = canEdit, can_merge = Capabilities.Allows(permission.Role, "contacts.merge") });
    }

    public async Task<ServiceResult<object>> ReviewAsync(Guid companyId, Guid actor, CancellationToken ct)
    {
        if (!await access.HasCapabilityAsync(companyId, actor, "contacts.edit", ct)) return ServiceResult<object>.Forbidden("Only an Owner or Admin may review shared contacts.");
        var rows = await db.Applicants.AsNoTracking().Where(x => x.CompanyId == companyId && x.MergedIntoId == null &&
            (x.NeedsReview || db.Leads.Any(c => c.CompanyId == companyId && c.ApplicantId == x.Id && c.ContactPoint != null && c.ContactPoint.CanonicalValue == null)))
            .OrderBy(x => x.CreatedOn).Take(101).Select(x => new { applicant_id = x.Id, name = x.Name, version = x.Version,
                lead_id = db.Leads.Where(l => l.CompanyId == companyId && l.ApplicantId == x.Id && !l.IsDeleted).OrderBy(l => l.CreatedOn).Select(l => (Guid?)l.Id).FirstOrDefault() }).ToListAsync(ct);
        return ServiceResult<object>.Ok(new { rows = rows.Take(100), more_results = rows.Count > 100 });
    }

    public async Task<ServiceResult<object>> EditContactAsync(Guid companyId, Guid contactId, Guid actor, SharedContactRequest request, CancellationToken ct)
    {
        if (!await access.HasCapabilityAsync(companyId, actor, "contacts.edit", ct)) return ServiceResult<object>.Forbidden("Shared-contact edit requires Owner/Admin permission.");
        if (!request.ConfirmSharedScope || !ReasonValid(request.Reason)) return ServiceResult<object>.ValidationError("Confirm the shared scope and give a reason (maximum 500 characters).");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await compatibility.LockAsync(companyId, ct);
        var contact = await db.ContactPoints.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == contactId, ct);
        if (contact == null) return ServiceResult<object>.NotFound("Contact not found.");
        if (contact.Version != request.ExpectedVersion) return ServiceResult<object>.Conflict("Contact changed. Reload the affected scope before editing.");
        var phone = PhoneIdentity.Parse(request.Phone, contact.DefaultRegion);
        if (phone.Canonical == null) return ServiceResult<object>.ValidationError("Enter a valid phone number with the appropriate country code.");
        if (await db.ContactPoints.AnyAsync(x => x.CompanyId == companyId && x.Id != contactId && x.CanonicalValue == phone.Canonical, ct))
            return ServiceResult<object>.Conflict("That canonical contact already exists. No contact or applicant was merged; administrator review is required.");
        var before = new { contact.RawValue, contact.CanonicalValue, contact.Version };
        contact.RawValue = phone.Raw; contact.CanonicalValue = phone.Canonical; contact.Version++;
        contact.UpdatedBy = actor; contact.UpdatedOn = DateTime.UtcNow;
        var leads = await db.Leads.Where(x => x.CompanyId == companyId && x.ContactPointId == contactId).ToListAsync(ct);
        foreach (var lead in leads) { lead.Mobile = phone.Canonical.TrimStart('+'); lead.UpdatedOn = DateTime.UtcNow; lead.UpdatedBy = actor; }
        var applicants = await db.Applicants.Where(x => x.CompanyId == companyId && db.ApplicantContacts.Any(l => l.CompanyId == companyId && l.ApplicantId == x.Id && l.ContactPointId == contactId)).ToListAsync(ct);
        foreach (var applicant in applicants)
        {
            applicant.Version++;
            compatibility.Audit(applicant, actor, "SharedContactEdit", request.Reason.Trim(), new { contact_id = contactId, before,
                after = new { contact.RawValue, contact.CanonicalValue, contact.Version }, lead_ids = leads.Where(x => x.ApplicantId == applicant.Id).Select(x => x.Id).ToArray() });
        }
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return ServiceResult<object>.Ok(new { affected_enquiries = leads.Count, affected_applicants = applicants.Count, version = contact.Version }, "Shared contact updated; original raw inputs and audit history retained.");
    }

    public async Task<ServiceResult<object>> DecideAsync(Guid companyId, Guid applicantId, Guid actor, ApplicantDecisionRequest request, bool merge, CancellationToken ct)
    {
        if (!await access.HasCapabilityAsync(companyId, actor, merge ? "contacts.merge" : "contacts.edit", ct))
            return ServiceResult<object>.Forbidden("You do not have permission for this applicant decision.");
        if (!ReasonValid(request.Reason)) return ServiceResult<object>.ValidationError("Give a review reason (maximum 500 characters).");
        if (merge && (!request.ConfirmSamePerson || request.TargetApplicantId == null || request.TargetApplicantId == applicantId))
            return ServiceResult<object>.ValidationError("Choose a different target and explicitly confirm these records represent the same person, not siblings sharing a phone.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await compatibility.LockAsync(companyId, ct);
        var source = await db.Applicants.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == applicantId && x.MergedIntoId == null, ct);
        if (source == null) return ServiceResult<object>.NotFound("Applicant unavailable or already merged.");
        if (source.Version != request.ExpectedVersion) return ServiceResult<object>.Conflict("Applicant changed. Reload before deciding.");
        if (!merge)
        {
            if (await db.Leads.AnyAsync(x => x.CompanyId == companyId && x.ApplicantId == source.Id && x.ContactPoint != null && x.ContactPoint.CanonicalValue == null, ct))
                return ServiceResult<object>.Conflict("Resolve unvalidated contacts before closing this review.");
            source.NeedsReview = false; source.Version++;
            compatibility.Audit(source, actor, "ReviewKeepSeparate", request.Reason.Trim(), new { applicant_id = source.Id });
        }
        else
        {
            var target = await db.Applicants.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == request.TargetApplicantId && x.MergedIntoId == null, ct);
            if (target == null) return ServiceResult<object>.NotFound("Target applicant unavailable.");
            if (target.Version != request.TargetVersion) return ServiceResult<object>.Conflict("Target applicant changed. Reload before merging.");
            var leads = await db.Leads.Where(x => x.CompanyId == companyId && x.ApplicantId == source.Id).ToListAsync(ct);
            var leadIds = leads.Select(x => x.Id).ToArray();
            var admissions = await db.Admissions.Where(x => x.CompanyId == companyId && leadIds.Contains(x.LeadId)).ToListAsync(ct);
            if (admissions.Any(x => x.ApplicantId != source.Id))
                return ServiceResult<object>.Conflict("An admission identity is already inconsistent. Review its merge mapping before merging; nothing was changed.");
            foreach (var admission in admissions)
            {
                var before = System.Text.Json.JsonSerializer.Serialize(admission);
                admission.OriginalApplicantId ??= admission.ApplicantId;
                admission.ApplicantId = target.Id; admission.Version++;
                admission.UpdatedBy = actor; admission.UpdatedOn = DateTime.UtcNow;
                db.EducationEvents.Add(new EducationEvent { CompanyId = companyId, LeadId = admission.LeadId,
                    EntityId = admission.Id, Version = admission.Version, Kind = "AdmissionIdentity", CreatedBy = actor,
                    RequestKey = Guid.NewGuid(), Description = "Verified same-person merge; financial commitment and original identity retained: " + request.Reason.Trim(),
                    BeforeJson = before, AfterJson = System.Text.Json.JsonSerializer.Serialize(admission) });
            }
            var links = await db.ApplicantContacts.Where(x => x.CompanyId == companyId && x.ApplicantId == source.Id).ToListAsync(ct);
            foreach (var link in links)
                if (!await db.ApplicantContacts.AnyAsync(x => x.CompanyId == companyId && x.ApplicantId == target.Id && x.ContactPointId == link.ContactPointId, ct))
                    db.ApplicantContacts.Add(new ApplicantContact { CompanyId = companyId, ApplicantId = target.Id,
                        ContactPointId = link.ContactPointId, RawValue = link.RawValue, Relationship = link.Relationship, CreatedBy = actor });
            foreach (var lead in leads) { lead.ApplicantId = target.Id; lead.UpdatedOn = DateTime.UtcNow; lead.UpdatedBy = actor; }
            source.MergedIntoId = target.Id; source.Version++; target.Version++;
            target.NeedsReview |= source.NeedsReview;
            compatibility.Audit(source, actor, "Merge", request.Reason.Trim(), new { from_applicant_id = source.Id,
                to_applicant_id = target.Id, source_name = source.Name, target_name = target.Name,
                moved_lead_ids = leads.Select(x => x.Id).ToArray(), original_contacts = links.Select(x => new { x.ContactPointId, x.Relationship, x.RawValue }).ToArray() });
            // Preserve source identity/mapping/contact history. No follow-up, assignment or status history is moved/deleted.
        }
        source.UpdatedBy = actor; source.UpdatedOn = DateTime.UtcNow;
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return ServiceResult<object>.Ok(new { applicant_id = merge ? request.TargetApplicantId : source.Id }, merge ? "Applicant mapping merged. All enquiry IDs/history preserved." : "Reviewed: applicant kept separate.");
    }
}
