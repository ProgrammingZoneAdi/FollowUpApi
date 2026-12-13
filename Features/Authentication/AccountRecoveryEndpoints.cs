using System.Security.Claims;
using FollowUpApi.Common;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;

namespace FollowUpApi.Features.Authentication;

public static class AccountRecoveryEndpoints
{
    public static IEndpointRouteBuilder MapAccountRecoveryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/auth/recovery-configuration", (RecoveryDelivery delivery) => Results.Ok(ApiResponse<object>.Ok(new
        {
            enabled = delivery.Enabled,
            test_delivery_only = delivery.Mode == "TestPickup"
        }))).AllowAnonymous();
        app.MapPost("/api/auth/forgot-password", (ForgotPasswordRequest request, RecoveryDelivery delivery, RecoveryQueue queue) =>
        {
            if (!delivery.Enabled) return Results.Json(ApiResponse<object>.Fail("Account recovery is not configured. Contact your institute administrator."), statusCode: 503);
            var email = request.Email?.Trim().ToLowerInvariant() ?? "";
            if (email.Length <= 254 && new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email)) queue.Enqueue(email);
            return Results.Ok(ApiResponse<object>.Ok(new { message = "If an eligible account exists, a reset link will be sent. Check your inbox or request a new link later." }));
        }).AllowAnonymous().RequireRateLimiting("recovery");
        app.MapPost("/api/auth/reset-password", async (RedeemAccountTokenRequest request, AccountRecoveryManager manager, CancellationToken ct) =>
            Map(await manager.ResetAsync(request, ct))).AllowAnonymous().RequireRateLimiting("token-redemption");
        app.MapPost("/api/auth/accept-invitation", async (RedeemAccountTokenRequest request, AccountRecoveryManager manager, CancellationToken ct) =>
            Map(await manager.AcceptAsync(request, ct))).AllowAnonymous().RequireRateLimiting("token-redemption");
        app.MapPost("/api/companies/{companyId:guid}/invitations", async (Guid companyId, ClaimsPrincipal user, InviteStaffRequest request, AccountRecoveryManager manager, CancellationToken ct) =>
            Map(await manager.InviteAsync(companyId, Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), request, ct)))
            .RequireAuthorization().RequireRateLimiting("invitations");
        app.MapGet("/api/companies/{companyId:guid}/capabilities", async (Guid companyId, ClaimsPrincipal user, ICompanyAccessService access, CancellationToken ct) =>
        {
            var permission = await access.CheckAccessAsync(companyId, Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!), ["Owner", "Admin", "Counsellor", "Staff"], ct);
            return permission.Status != CompanyAccessStatus.Granted ? Results.Forbid() : Results.Ok(ApiResponse<object>.Ok(new
            {
                capabilities = Capabilities.Names.Where(name => Capabilities.Allows(permission.Role, name)).ToArray()
            }));
        }).RequireAuthorization();
        return app;
    }

    private static IResult Map(ServiceResult<object> result) => Results.Json(
        result.Success ? ApiResponse<object>.Ok(result.Data!, result.Message) : ApiResponse<object>.Fail(result.Message),
        statusCode: result.Status switch
        {
            ServiceResultStatus.Success => 200, ServiceResultStatus.ValidationError => 400,
            ServiceResultStatus.Forbidden => 403, ServiceResultStatus.NotFound => 404,
            ServiceResultStatus.Conflict => 409, _ => 500
        });
}
