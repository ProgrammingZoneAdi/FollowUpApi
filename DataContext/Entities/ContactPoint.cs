namespace FollowUpApi.DataContext.Entities;

public class ContactPoint : CompanyBaseEntity
{
    public string RawValue { get; set; } = "";
    public string? CanonicalValue { get; set; }
    public string DefaultRegion { get; set; } = "IN";
    public long Version { get; set; } = 1;
}

public class ApplicantContact : CompanyBaseEntity
{
    public Guid ApplicantId { get; set; }
    public Applicant Applicant { get; set; } = null!;
    public Guid ContactPointId { get; set; }
    public ContactPoint ContactPoint { get; set; } = null!;
    public string Relationship { get; set; } = "Unknown";
    public string RawValue { get; set; } = "";
}

public class ApplicantAudit : CompanyBaseEntity
{
    public Guid ApplicantId { get; set; }
    public Applicant Applicant { get; set; } = null!;
    public string Action { get; set; } = "";
    public string Reason { get; set; } = "";
    public string MappingJson { get; set; } = "{}";
}
