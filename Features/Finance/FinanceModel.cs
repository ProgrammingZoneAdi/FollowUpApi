using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Finance;

public static class FinanceModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<Admission>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        b.Entity<FeeAccount>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        b.Entity<FeeAccount>().HasIndex(x => new { x.CompanyId, x.AdmissionId }).IsUnique();
        b.Entity<FeeAccount>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<FeeAccount>().HasOne<Admission>().WithMany().HasForeignKey(x => new { x.CompanyId, x.AdmissionId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeeEntry>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        b.Entity<FeeEntry>().HasIndex(x => new { x.CompanyId, x.UniqueKey }).IsUnique();
        b.Entity<FeeEntry>().HasOne<FeeAccount>().WithMany().HasForeignKey(x => new { x.CompanyId, x.FeeAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeeEntry>().HasOne<FeeEntry>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ReceiptId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<FeeLink>().HasIndex(x => new { x.CompanyId, x.RequestKey }).IsUnique();
        b.Entity<FeeLink>().HasIndex(x => new { x.Merchant, x.Mode, x.ProviderId }).IsUnique().HasFilter("\"ProviderId\" <> ''");
        b.Entity<FeeLink>().HasOne<FeeAccount>().WithMany().HasForeignKey(x => new { x.CompanyId, x.FeeAccountId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<PaymentInbox>().HasIndex(x => new { x.Merchant, x.Mode, x.EventId }).IsUnique();
        b.Entity<PaymentInbox>().HasIndex(x => new { x.State, x.NextAttempt });
    }
}
