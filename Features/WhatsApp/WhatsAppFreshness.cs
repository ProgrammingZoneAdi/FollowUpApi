using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace FollowUpApi.Features.WhatsApp;

public sealed class WhatsAppFreshness(AppDbContext db, IWhatsAppCloud cloud)
{
    public async Task<bool> RefreshOne(CancellationToken ct)
    {
        WhatsAppAccount? account; Guid lease;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var now = DateTime.UtcNow; var threshold = now.AddHours(-12);
            account = (await db.WhatsAppAccounts.FromSqlInterpolated($"SELECT * FROM \"WhatsAppAccounts\" WHERE \"Enabled\" AND (\"SyncedAt\" IS NULL OR \"SyncedAt\" < {threshold}) AND (\"SyncRetryAt\" IS NULL OR \"SyncRetryAt\" <= {now}) AND (\"SyncLease\" IS NULL OR \"SyncLeaseUntil\" < {now}) ORDER BY \"SyncedAt\" NULLS FIRST FOR UPDATE SKIP LOCKED LIMIT 1").ToListAsync(ct)).SingleOrDefault();
            if (account == null) return false;
            lease = Guid.NewGuid(); account.SyncLease = lease; account.SyncLeaseUntil = now.AddMinutes(2); account.SyncAttempts++;
            await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        }
        var version = account.Version; string? templates = null; Exception? failure = null;
        try { templates = await cloud.Sync(account, ct); } // Outside the claim transaction.
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) { failure = ex; }
        db.ChangeTracker.Clear();
        await using var finish = await db.Database.BeginTransactionAsync(ct);
        account = (await db.WhatsAppAccounts.FromSqlInterpolated($"SELECT * FROM \"WhatsAppAccounts\" WHERE \"Id\" = {account.Id} FOR UPDATE").ToListAsync(ct)).Single();
        if (account.SyncLease != lease || account.Version != version) return true;
        account.SyncLease = null; account.SyncLeaseUntil = null;
        if (failure == null)
        {
            account.TemplatesJson = templates!; account.SyncedAt = DateTime.UtcNow; account.SyncAttempts = 0; account.SyncRetryAt = null;
            account.Health = "Managed account/template refresh succeeded; delivery still requires provider evidence.";
        }
        else if (failure is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden })
        {
            account.Enabled = false; account.Health = "Provider access revoked. Owner must review credentials and explicitly enable again.";
        }
        else
        {
            account.SyncRetryAt = DateTime.UtcNow.AddMinutes(account.SyncAttempts >= 6 ? 1440 : Math.Min(60, Math.Pow(2, account.SyncAttempts)));
            if (account.SyncAttempts >= 6) account.SyncAttempts = 0;
            account.Health = "Refresh temporarily unavailable. Relevant queued work waits; bounded retry scheduled. " + failure.GetType().Name;
        }
        account.Version++; await db.SaveChangesAsync(ct); await finish.CommitAsync(ct); db.ChangeTracker.Clear(); return true;
    }
}
