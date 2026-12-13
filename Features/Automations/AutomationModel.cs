using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Automations;

public static class AutomationModel
{
    public static void Configure(ModelBuilder b)
    {
        b.Entity<AutomationRule>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        b.Entity<AutomationRule>().HasIndex(x => new { x.CompanyId, x.Flow }).IsUnique();
        b.Entity<AutomationRule>().Property(x => x.Version).IsConcurrencyToken();
        b.Entity<AutomationRun>().HasIndex(x => new { x.CompanyId, x.RuleId, x.SourceId, x.SourceVersion, x.Phase }).IsUnique();
        b.Entity<AutomationRun>().HasIndex(x => new { x.CompanyId, x.TestRequestId }).IsUnique();
        b.Entity<AutomationRun>().HasIndex(x => new { x.State, x.DueAt });
        b.Entity<AutomationRun>().HasOne<AutomationRule>().WithMany().HasForeignKey(x => new { x.CompanyId, x.RuleId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AutomationRun>().HasOne<Lead>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LeadId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        b.Entity<AutomationRun>().HasOne<WhatsAppConversation>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ConversationId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
