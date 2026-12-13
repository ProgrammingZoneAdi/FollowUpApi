namespace FollowUpApi.DataContext.Entities;

// Raw bearer tokens are delivered once, never stored in this table.
public sealed class AccountToken
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string TokenHash { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public Guid? UserId { get; set; }
    public long SecurityVersion { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid? InvitedBy { get; set; }
    public string Email { get; set; } = string.Empty;
    public string Mobile { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Role { get; set; } = string.Empty;
    public DateTime CreatedOn { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresOn { get; set; }
    public DateTime? ConsumedOn { get; set; }
}
