using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Workspace;

namespace FollowUpApi.Features.Education;

public static class DemoSchedulePolicy
{
    public static void Validate(DemoBooking candidate, IEnumerable<DemoBooking> existing, int capacity)
    {
        var overlaps = existing.Where(x => x.Id != candidate.Id && !x.IsDeleted && x.Outcome != "Cancelled"
            && x.StartsAt < candidate.EndsAt && x.EndsAt > candidate.StartsAt).ToArray();
        if (overlaps.Any(x => x.LeadId == candidate.LeadId)) throw new WorkspaceException(409, "This enquiry already has an overlapping demo.");
        var assigned = overlaps.Where(x => x.CounsellorId == candidate.CounsellorId).ToArray();
        if (assigned.Any(x => x.IntakeId != candidate.IntakeId || x.StartsAt != candidate.StartsAt || x.EndsAt != candidate.EndsAt || x.Location != candidate.Location))
            throw new WorkspaceException(409, "Counsellor has a different overlapping appointment.");
        if (assigned.Length >= capacity) throw new WorkspaceException(409, "The resulting demo session exceeds capacity.");
    }
}
