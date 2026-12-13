using System.Text.Json.Serialization;

namespace FollowUpApi.Features.Leads;

public sealed class ChangeLeadStatusRequest
{
    [JsonPropertyName("next_follow_up_date")]
    public DateTimeOffset? NextFollowUpDate { get; set; }

    [JsonPropertyName("expected_updated_on")]
    public DateTimeOffset? ExpectedUpdatedOn { get; set; }

    [JsonRequired]
    [JsonPropertyName("status")]
    public string Status { get; set; } = string.Empty;

    [JsonPropertyName("lost_reason")]
    public string? LostReason { get; set; }

    [JsonPropertyName("remarks")]
    public string? Remarks { get; set; }
}
