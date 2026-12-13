using System.Security.Claims;
using System.Threading.RateLimiting;
using FollowUpApi.DataContext;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Common;

public static class AccountSecurityRegistration
{
    public static void AddAccountRateLimits(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = 429;
            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.Headers.RetryAfter = "900";
                await context.HttpContext.Response.WriteAsJsonAsync(new { success = false,
                    message = "Too many attempts. Please wait before trying again." }, token);
            };
            foreach (var (name, limit) in new[] { ("login", 30), ("recovery", 5), ("token-redemption", 30), ("invitations", 20), ("push-receipt", 180), ("capture", 60) })
                options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
                    name + ":" + context.Connection.RemoteIpAddress,
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = limit, Window = TimeSpan.FromMinutes(15), QueueLimit = 0 }));
        });
    }

    public static async Task ValidateSession(TokenValidatedContext context)
    {
        var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var version = context.Principal?.FindFirstValue("security_version");
        if (!Guid.TryParse(id, out var userId) || !long.TryParse(version, out var securityVersion))
        {
            context.Fail("Session expired. Sign in again.");
            return;
        }
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDbContext>();
        var valid = await db.AppUsers.AsNoTracking().AnyAsync(user => user.Id == userId
            && !user.IsDeleted && user.Status == "Active" && user.SecurityVersion == securityVersion
            && db.LinkCompanyUsers.Any(link => link.UserId == userId && !link.IsDeleted && link.Status == "Active"
                && link.Company != null && !link.Company.IsDeleted && link.Company.Status == "Active"), context.HttpContext.RequestAborted);
        if (!valid) context.Fail("Session expired or access revoked. Sign in again.");
    }
}
