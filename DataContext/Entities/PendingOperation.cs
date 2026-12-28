namespace FollowUpApi.DataContext.Entities;

// Server-side recovery envelope. Exact payload remains immutable after preparation.
public sealed class PendingOperation : CompanyBaseEntity
{
    public Guid ActorId { get; set; }
    public Guid ScopeId { get; set; }
    public string Kind { get; set; } = "";
    public string Payload { get; set; } = "";
    public string State { get; set; } = "Pending";
    public string Result { get; set; } = "";
    public bool Acknowledged { get; set; }
}
