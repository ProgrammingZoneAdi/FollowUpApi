using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Reporting;

public static class ReportingCapture
{
    public static async Task Capture(AppDbContext db, CancellationToken ct)
    {
        var events = new List<(CompanyBaseEntity Entity, string Kind, Guid Lead, DateTime At, Guid? Course, Guid? Intake)>();
        foreach (var entry in db.ChangeTracker.Entries().ToArray())
        {
            if (entry.State == EntityState.Added)
            {
                switch (entry.Entity)
                {
                    case Lead l: events.Add((l, "Enquiry", l.Id, l.CreatedOn, l.CourseId, l.IntakeId)); break;
                    case LeadFollowUp f: events.Add((f, "Interaction", f.LeadId, f.FollowUpDate, null, null)); break;
                    case DemoBooking d: events.Add((d, "DemoBooked", d.LeadId, d.CreatedOn, d.CourseId, d.IntakeId)); break;
                    case FeeAccount a:
                        var commitment = db.Admissions.Local.FirstOrDefault(x => x.Id == a.AdmissionId && x.CompanyId == a.CompanyId)
                            ?? await db.Admissions.AsNoTracking().SingleAsync(x => x.Id == a.AdmissionId && x.CompanyId == a.CompanyId, ct);
                        events.Add((a, "FeeAccount", a.LeadId, a.CreatedOn, commitment.CourseId, commitment.IntakeId)); break;
                    case FeeEntry f:
                        var account = db.FeeAccounts.Local.FirstOrDefault(a => a.Id == f.FeeAccountId && a.CompanyId == f.CompanyId)
                            ?? await db.FeeAccounts.AsNoTracking().SingleAsync(a => a.Id == f.FeeAccountId && a.CompanyId == f.CompanyId, ct);
                        var admission = db.Admissions.Local.FirstOrDefault(x => x.Id == account.AdmissionId && x.CompanyId == f.CompanyId)
                            ?? await db.Admissions.AsNoTracking().SingleAsync(x => x.Id == account.AdmissionId && x.CompanyId == f.CompanyId, ct);
                        events.Add((f, "Ledger", account.LeadId, f.OccurredAt, admission.CourseId, admission.IntakeId)); break;
                }
            }
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                if (entry.Entity is Admission a && a.State == "Confirmed" && (entry.State == EntityState.Added || entry.Property("State").OriginalValue as string != "Confirmed"))
                    events.Add((a, "AdmissionConfirmed", a.LeadId, a.ConfirmedOn ?? DateTime.UtcNow, a.CourseId, a.IntakeId));
                if (entry.Entity is DemoBooking d && d.Outcome == "Attended" && (entry.State == EntityState.Added || entry.Property("Outcome").OriginalValue as string != "Attended"))
                    events.Add((d, "DemoAttended", d.LeadId, d.UpdatedOn ?? DateTime.UtcNow, d.CourseId, d.IntakeId));
            }
        }
        foreach (var item in events)
        {
            if (db.ReportingAttributions.Local.Any(x => x.CompanyId == item.Entity.CompanyId && x.EntityId == item.Entity.Id && x.Kind == item.Kind)
                || await db.ReportingAttributions.AnyAsync(x => x.CompanyId == item.Entity.CompanyId && x.EntityId == item.Entity.Id && x.Kind == item.Kind, ct)) continue;
            var lead = db.Leads.Local.FirstOrDefault(x => x.CompanyId == item.Entity.CompanyId && x.Id == item.Lead)
                ?? await db.Leads.AsNoTracking().SingleAsync(x => x.CompanyId == item.Entity.CompanyId && x.Id == item.Lead, ct);
            db.ReportingAttributions.Add(new() { CompanyId = lead.CompanyId, Kind = item.Kind, EntityId = item.Entity.Id, LeadId = lead.Id,
                CourseId = item.Course ?? lead.CourseId, IntakeId = item.Intake ?? lead.IntakeId, SourceId = lead.SourceId,
                CounsellorId = item.Entity is DemoBooking demo ? demo.CounsellorId : lead.AssignedToUserId,
                EventAt = item.At, CreatedBy = item.Entity.UpdatedBy ?? item.Entity.CreatedBy });
        }
    }
}
