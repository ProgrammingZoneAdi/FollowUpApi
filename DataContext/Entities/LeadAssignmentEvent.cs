namespace FollowUpApi.DataContext.Entities;

public sealed class LeadAssignmentEvent : CompanyBaseEntity
{
    public Guid LeadId { get; set; }
    public Guid? PreviousUserId { get; set; }
    public Guid? AssignedUserId { get; set; }
    public string Description { get; set; } = "";
}
