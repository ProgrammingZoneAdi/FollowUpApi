using System.Security.Claims;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.WhatsApp;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Common;

public sealed class OperationRecovery(AppDbContext db, ICompanyAccessService access, IConfiguration config, WhatsAppManager wa, FinanceManager finance)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private async Task Permit(Guid tenant, Guid actor, string kind, Guid scope, CancellationToken ct)
    {
        if (kind == "message") { await wa.Conversation(tenant, actor, scope, ct); return; }
        FinanceManager.Require(kind == "manual", "Unknown operation type.");
        FinanceManager.Require(await access.HasCapabilityAsync(tenant, actor, "finance.collect", ct), "Collection permission required.", 403);
        await finance.View(tenant, actor, scope, ct);
    }
    public async Task<object> Current(Guid tenant, Guid actor, string kind, Guid scope, CancellationToken ct)
    {
        await Permit(tenant, actor, kind, scope, ct);
        return new { operation = await db.PendingOperations.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.ActorId == actor && x.Kind == kind && x.ScopeId == scope && !x.Acknowledged, ct) };
    }
    public async Task<object> Prepare(Guid tenant, Guid actor, string kind, Guid scope, JsonElement payload, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
        await Permit(tenant, actor, kind, scope, ct);
        // Canonical typed serialization strips unknown properties, preserving the original Version and RequestKey.
        FinanceManager.Require(payload.ValueKind == JsonValueKind.Object, "Provide a valid operation object.");
        var requestKey = kind == "manual" ? payload.Deserialize<ManualFee>(Json)?.RequestKey : payload.Deserialize<MessageDraft>(Json)?.RequestKey;
        FinanceManager.Require(requestKey.HasValue && requestKey != Guid.Empty, "A durable request identity is required.");
        var exact = kind == "manual" ? JsonSerializer.Serialize(payload.Deserialize<ManualFee>(Json)!, Json)
            : JsonSerializer.Serialize(payload.Deserialize<MessageDraft>(Json)!, Json);
        FinanceManager.Require(exact.Length <= 16000, "Operation is too large.");
        var existing = await db.PendingOperations.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.ActorId == actor && x.Kind == kind && x.ScopeId == scope && !x.Acknowledged, ct);
        if (existing != null) { FinanceManager.Require(existing.Payload == exact, "Resolve the previous submitted operation before starting a different one.", 409); return existing; }
        var row = new PendingOperation { CompanyId = tenant, ActorId = actor, ScopeId = scope, Kind = kind, Payload = exact, CreatedBy = actor };
        db.Add(row); await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return row;
    }
    public async Task<object> Resolve(Guid tenant, Guid actor, Guid id, bool acknowledge, CancellationToken ct)
    {
        var row = await db.PendingOperations.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.ActorId == actor && x.Id == id, ct)
            ?? throw new WorkspaceException(404, "Operation not found.");
        await Permit(tenant, actor, row.Kind, row.ScopeId, ct);
        if (acknowledge)
        {
            FinanceManager.Require(row.State is "Confirmed" or "Rejected", "Reconcile the unknown outcome first.", 409);
            row.Acknowledged = true; await db.SaveChangesAsync(ct); return row;
        }
        if (row.State != "Pending") return row;
        try
        {
            var result = row.Kind == "manual"
                ? await finance.Manual(tenant, actor, row.ScopeId, JsonSerializer.Deserialize<ManualFee>(row.Payload, Json)!, ct)
                : await wa.Queue(tenant, actor, row.ScopeId, JsonSerializer.Deserialize<MessageDraft>(row.Payload, Json)!, ct);
            row.State = "Confirmed"; row.Result = JsonSerializer.Serialize(result, Json);
        }
        catch (WorkspaceException ex) when (ex.Status is 400 or 403 or 404 or 409)
        {
            // Never flush tracked changes from a rolled-back multi-step payment when saving rejection.
            if (row.Kind == "manual")
            {
                db.ChangeTracker.Clear();
                db.Attach(row);
            }
            row.State = "Rejected"; row.Result = ex.Message;
        }
        // If this response/save is lost, the next resolution replays the same business key, never a new payload.
        await db.SaveChangesAsync(ct); return row;
    }
}

public static class OperationRecoveryEndpoints
{
    public static void MapOperationRecovery(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/companies/{tenant:guid}/operations/recovery").RequireAuthorization();
        g.AddEndpointFilter(async (context, next) => { context.HttpContext.Response.Headers.CacheControl = "no-store"; try { return await next(context); }
            catch (WorkspaceException ex) { return Results.Json(new { message = ex.Message }, statusCode: ex.Status); }
            catch (JsonException) { return Results.BadRequest(new { message = "Invalid submitted operation." }); }
            catch (DbUpdateException) { return Results.Conflict(new { message = "Another operation exists. Reload and reconcile it." }); } });
        static Guid Actor(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);
        g.MapGet("/{kind}/{scope:guid}", (Guid tenant, string kind, Guid scope, ClaimsPrincipal u, OperationRecovery m, CancellationToken ct) => m.Current(tenant, Actor(u), kind, scope, ct));
        g.MapPost("/{kind}/{scope:guid}", (Guid tenant, string kind, Guid scope, JsonElement payload, ClaimsPrincipal u, OperationRecovery m, CancellationToken ct) => m.Prepare(tenant, Actor(u), kind, scope, payload, ct));
        g.MapPost("/{id:guid}/resolve", (Guid tenant, Guid id, ClaimsPrincipal u, OperationRecovery m, CancellationToken ct) => m.Resolve(tenant, Actor(u), id, false, ct));
        g.MapPost("/{id:guid}/acknowledge", (Guid tenant, Guid id, ClaimsPrincipal u, OperationRecovery m, CancellationToken ct) => m.Resolve(tenant, Actor(u), id, true, ct));
    }
}
