namespace FollowUpApi.DataContext.Entities;

public class Company : BaseEntity
{
    public string? TimeZone { get; set; }
    public long SetupVersion { get; set; } = 1;
    public bool ImportNotNeeded { get; set; }
    public Guid? SetupEnquiryId { get; set; }
    public string CompanyName { get; set; } = string.Empty;

    public string OwnerName { get; set; } = string.Empty;

    public string Mobile { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;

    public string Status { get; set; } = "Active";
}
