namespace FollowUpApi.DataContext.Entities;

public sealed class StaffHandover : CompanyBaseEntity
{
    public Guid RequestKey { get; set; }
    public Guid FromUserId { get; set; }
    public Guid? ToUserId { get; set; }
    public string PreviewHash { get; set; } = "";
    public string Detail { get; set; } = "";
}
