using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.WhatsApp;

public static class WhatsAppModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<WhatsAppAccount>().HasIndex(x => x.CompanyId).IsUnique();
        b.Entity<WhatsAppAccount>().HasIndex(x => x.PhoneId).IsUnique();
        b.Entity<WhatsAppAccount>().HasIndex(x => x.WabaId).IsUnique();
        b.Entity<WhatsAppAccount>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<WhatsAppConversation>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        b.Entity<WhatsAppConversation>().HasIndex(x => new { x.CompanyId, x.Recipient }).IsUnique();
        b.Entity<WhatsAppConversation>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<WhatsAppMessage>().HasIndex(x => new { x.CompanyId, x.RequestKey }).IsUnique();
        b.Entity<WhatsAppMessage>().HasIndex(x => new { x.CompanyId, x.ProviderId }).IsUnique().HasFilter("\"ProviderId\" <> ''");
        b.Entity<WhatsAppMessage>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<WhatsAppMessage>().HasOne<WhatsAppConversation>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ConversationId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WhatsAppMessage>().HasOne<Lead>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LeadId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WhatsAppConsent>().HasOne<WhatsAppConversation>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ConversationId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<WhatsAppEvent>().HasIndex(x => new { x.CompanyId, x.EventKey }).IsUnique();
        b.Entity<WhatsAppEvent>().HasOne<WhatsAppConversation>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ConversationId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
