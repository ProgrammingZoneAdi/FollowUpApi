using System.Text.Json.Serialization;

namespace FollowUpApi.Features.Capture;

public sealed record AssignmentRule(Guid? CourseId, string TeamName, Guid[] Members);
public sealed record FormWrite(long Version, string Title, string Description, string BrandName, string ConsentText,
    Guid SourceId, string Campaign, Guid[] CourseIds, bool AllowIntake, bool AllowEmail, bool Active, AssignmentRule[] Rules, bool AllowWhatsApp = false);
// No trusted tenant, actor, source, campaign or assignee field in the public contract.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CaptureInput(Guid EventKey, string Challenge, string Name, string Phone, Guid CourseId,
    Guid? IntakeId, string? Email, string Relationship, bool ContactPermission, string? Website, bool WhatsAppPermission = false);
public sealed record RecoveryInput(long Version, string Action, CaptureInput? Corrected, string Reason);
public sealed record CaptureChallenge(Guid FormId, long Version, DateTime Issued);
