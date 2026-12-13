using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;

namespace FollowUpApi.Features.Education;

public static class EducationTransition
{
    public static readonly IReadOnlyDictionary<string, string> Projection = new Dictionary<string, string>
    {
        ["Enquiry"] = "New", ["Counselling"] = "Contacted", ["Demo planned"] = "Contacted",
        ["Demo attended"] = "Qualified", ["Admission pending"] = "Qualified",
        ["Admitted"] = "Won", ["Not proceeding"] = "Lost"
    };

    public static string Display(Lead lead, Admission? admission) => admission?.State == "Confirmed"
        ? "Admitted (payment independent)" : lead.Status == "Won" ? "Legacy won / unverified" : lead.EducationStage ?? "Not reviewed";

    public static void Apply(AppDbContext db, Lead lead, string stage, Guid actor)
    {
        var status = Projection[stage];
        if (lead.Status != status)
            db.LeadStatusHistories.Add(new LeadStatusHistory { CompanyId = lead.CompanyId, LeadId = lead.Id,
                OldStatus = lead.Status, NewStatus = status, Remarks = "Education stage explicitly changed to " + stage, CreatedBy = actor });
        lead.Status = status;
        lead.EducationStage = stage;
        lead.NextFollowUpDate = LeadSchedule.Resolve(status, lead.NextFollowUpDate, null, false);
        lead.LostReason = status == "Lost" ? "Education stage: Not proceeding" : "";
        lead.UpdatedOn = DateTime.UtcNow;
        lead.UpdatedBy = actor;
    }
}
