namespace FollowUpApi.DataContext.Entities;

// Immutable attribution captured with new business writes. Missing historical snapshots
// are deliberately unknown, never reconstructed from today's assignment or source.
public sealed class ReportingAttribution : CompanyBaseEntity
{
    public string Kind { get; set; } = "";
    public Guid EntityId { get; set; }
    public Guid LeadId { get; set; }
    public Guid? CourseId { get; set; }
    public Guid? IntakeId { get; set; }
    public Guid? SourceId { get; set; }
    public Guid? CounsellorId { get; set; }
    public DateTime EventAt { get; set; }
}
