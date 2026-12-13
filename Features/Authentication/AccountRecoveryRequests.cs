using System.Text.Json.Serialization;

namespace FollowUpApi.Features.Authentication;

public sealed record ForgotPasswordRequest([property: JsonPropertyName("email")] string? Email);
public sealed record RedeemAccountTokenRequest(
    [property: JsonPropertyName("token")] string? Token,
    [property: JsonPropertyName("password")] string? Password);
public sealed record InviteStaffRequest(
    [property: JsonPropertyName("email")] string? Email,
    [property: JsonPropertyName("mobile")] string? Mobile,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("role")] string? Role);
