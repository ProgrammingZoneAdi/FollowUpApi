using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Reminders;

// Called by every EF SaveChanges path, including legacy managers and imports.
// These rows commit/roll back in the same transaction as the business write.
public static class ReminderCapture
{
    public static void Stage(AppDbContext db)
    {
        db.ChangeTracker.DetectChanges();
        foreach (var entry in db.ChangeTracker.Entries<Lead>().ToArray())
        {
            var changed = entry.State == EntityState.Added || entry.State == EntityState.Modified &&
                new[] { nameof(Lead.NextFollowUpDate), nameof(Lead.AssignedToUserId), nameof(Lead.Status), nameof(Lead.IsDeleted) }
                .Any(name => entry.Property(name).IsModified);
            if (!changed) continue;
            // Do not enqueue twice when SaveChanges is retried before AcceptAllChanges.
            if (db.ReminderSignals.Local.Any(x => x.SourceKind == "Sales" && x.SourceId == entry.Entity.Id && db.Entry(x).State == EntityState.Added)) continue;
            entry.Entity.ReminderVersion++;
            db.ReminderSignals.Add(new ReminderSignal { CompanyId = entry.Entity.CompanyId, SourceKind = "Sales", SourceId = entry.Entity.Id,
                SourceVersion = entry.Entity.ReminderVersion, CreatedBy = entry.Entity.UpdatedBy ?? entry.Entity.CreatedBy });
        }
        foreach (var entry in db.ChangeTracker.Entries<DemoBooking>().Where(x => x.State is EntityState.Added or EntityState.Modified).ToArray())
        {
            if (db.ReminderSignals.Local.Any(x => x.SourceKind == "Demo" && x.SourceId == entry.Entity.Id && db.Entry(x).State == EntityState.Added)) continue;
            db.ReminderSignals.Add(new ReminderSignal { CompanyId = entry.Entity.CompanyId, SourceKind = "Demo", SourceId = entry.Entity.Id,
                SourceVersion = entry.Entity.Version, CreatedBy = entry.Entity.UpdatedBy ?? entry.Entity.CreatedBy });
        }
    }
}
