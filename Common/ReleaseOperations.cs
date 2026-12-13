using System.Collections.Concurrent;
using System.Security.Claims;
using FollowUpApi.DataContext;
using FollowUpApi.Domain.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Common;

public static class WorkerPulse
{
    private static readonly ConcurrentDictionary<string, (DateTime At, bool Ok)> Pulses = new();
    public static void Record(string name, bool ok) => Pulses[name] = (DateTime.UtcNow, ok);
    public static object[] Snapshot(IConfiguration config) => new[] { "Reminders", "Payments", "WhatsApp", "Automations" }.Select(name =>
    {
        var enabled = config.GetValue(name + ":WorkerEnabled", true);
        var found = Pulses.TryGetValue(name, out var pulse);
        return (object)new { name, enabled, lastCycleUtc = found ? (DateTime?)pulse.At : null,
            state = !enabled ? "Disabled" : !found ? "Starting" : !pulse.Ok ? "Failed" : DateTime.UtcNow - pulse.At > TimeSpan.FromMinutes(2) ? "Stale" : "Running" };
    }).ToArray();
}

public static class ReleaseOperations
{
    public static void MapReleaseOperations(this WebApplication app)
    {
        app.MapGet("/health/live", () => Results.Ok(new { status = "Alive" })).AllowAnonymous();
        app.MapGet("/health/ready", async (AppDbContext db, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct); timeout.CancelAfter(TimeSpan.FromSeconds(5));
                var ready = await db.Database.CanConnectAsync(timeout.Token) && !(await db.Database.GetPendingMigrationsAsync(timeout.Token)).Any();
                return Results.Json(new { status = ready ? "Ready" : "Not ready" }, statusCode: ready ? 200 : 503);
            }
            catch (Exception) { return Results.Json(new { status = "Not ready" }, statusCode: 503); }
        }).AllowAnonymous();
        app.MapGet("/api/companies/{tenant:guid}/operations", async (Guid tenant, ClaimsPrincipal principal, ICompanyAccessService access, AppDbContext db, IConfiguration config, HttpContext context, CancellationToken ct) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            if (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)
                || (await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin"], ct)).Status != CompanyAccessStatus.Granted)
                return Results.StatusCode(403);
            return Results.Ok(new { observedAt = DateTime.UtcNow, workers = WorkerPulse.Snapshot(config),
                pendingSignals = await db.ReminderSignals.CountAsync(x => x.CompanyId == tenant && x.ProcessedOn == null, ct),
                failedReminders = await db.ReminderJobs.CountAsync(x => x.CompanyId == tenant && x.State == "Failed", ct),
                uncertainMessages = await db.WhatsAppMessages.CountAsync(x => x.CompanyId == tenant && x.State == "Unknown", ct),
                paymentReview = await db.PaymentInbox.CountAsync(x => x.CompanyId == tenant && (x.State == "Failed" || x.State == "Review"), ct),
                note = "Process-local worker cycles and tenant queue counts, not provider delivery proof. Recovery email dispatch is best effort; request a new link after a restart." });
        }).RequireAuthorization();
    }
}
