namespace FollowUpApi.DataContext.Entities;

public class Applicant : CompanyBaseEntity
{
    public string Name { get; set; } = "";
    public Guid? LegacyLeadId { get; set; }
    public Guid? MergedIntoId { get; set; }
    public Applicant? MergedInto { get; set; }
    public long Version { get; set; } = 1;
    public bool NeedsReview { get; set; }
}
