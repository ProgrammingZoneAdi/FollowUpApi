using FollowUpApi.DataContext.Entities;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.DataContext;

public class AppDbContext : DbContext
{
    public DbSet<PendingOperation> PendingOperations => Set<PendingOperation>();
    public DbSet<ReportingAttribution> ReportingAttributions => Set<ReportingAttribution>();
    public DbSet<StaffHandover> StaffHandovers => Set<StaffHandover>();

    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<AutomationRule> AutomationRules => Set<AutomationRule>();
    public DbSet<AutomationRun> AutomationRuns => Set<AutomationRun>();
    public DbSet<WhatsAppAccount> WhatsAppAccounts => Set<WhatsAppAccount>();
    public DbSet<WhatsAppConversation> WhatsAppConversations => Set<WhatsAppConversation>();
    public DbSet<WhatsAppMessage> WhatsAppMessages => Set<WhatsAppMessage>();
    public DbSet<WhatsAppConsent> WhatsAppConsents => Set<WhatsAppConsent>();
    public DbSet<WhatsAppEvent> WhatsAppEvents => Set<WhatsAppEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.Entity<PendingOperation>().HasIndex(x => new { x.CompanyId, x.ActorId, x.ScopeId, x.Kind }).IsUnique().HasFilter("NOT \"Acknowledged\"");
        modelBuilder.Entity<Company>().Property(x => x.SetupVersion).IsConcurrencyToken();
        modelBuilder.Entity<StaffHandover>().HasIndex(x => new { x.CompanyId, x.RequestKey }).IsUnique();
        modelBuilder.Entity<ReportingAttribution>().HasIndex(x => new { x.CompanyId, x.Kind, x.EntityId }).IsUnique();
        modelBuilder.Entity<ReportingAttribution>().HasOne<Lead>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LeadId }).HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        Features.Automations.AutomationModel.Configure(modelBuilder);
        Features.WhatsApp.WhatsAppModel.Configure(modelBuilder);
        Features.Finance.FinanceModel.Configure(modelBuilder);
        modelBuilder.Entity<CaptureForm>().HasIndex(x => x.PublicKey).IsUnique();
        modelBuilder.Entity<CaptureForm>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        modelBuilder.Entity<CaptureForm>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<CaptureEvent>().HasIndex(x => new { x.FormId, x.EventKey }).IsUnique();
        modelBuilder.Entity<CaptureEvent>().HasIndex(x => new { x.CompanyId, x.CreatedOn });
        modelBuilder.Entity<CaptureEvent>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<CaptureEvent>().HasOne<CaptureForm>().WithMany().HasForeignKey(x => new { x.CompanyId, x.FormId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<CaptureEvent>().HasOne<Lead>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LeadId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Lead>().Property(x => x.ReminderVersion).IsConcurrencyToken();
        modelBuilder.Entity<ReminderSignal>().HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId, x.SourceVersion }).IsUnique();
        modelBuilder.Entity<ReminderSignal>().HasIndex(x => new { x.ProcessedOn, x.CreatedOn });
        modelBuilder.Entity<ReminderJob>().HasIndex(x => new { x.CompanyId, x.SourceKind, x.SourceId, x.SourceVersion, x.Purpose, x.RecipientId }).IsUnique();
        modelBuilder.Entity<ReminderJob>().HasIndex(x => new { x.State, x.DueAt });
        modelBuilder.Entity<ReminderJob>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<ReminderSettings>().HasIndex(x => x.CompanyId).IsUnique();
        modelBuilder.Entity<ReminderSettings>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<BrowserPushSubscription>().HasIndex(x => x.EndpointHash).IsUnique();
        modelBuilder.Entity<ReminderPushAttempt>().HasIndex(x => new { x.JobId, x.SubscriptionId, x.Generation }).IsUnique();
        modelBuilder.Entity<ReminderPushAttempt>().HasIndex(x => x.ReceiptHash).IsUnique();
        modelBuilder.Entity<ReminderPushAttempt>().HasIndex(x => new { x.State, x.DueAt });
        modelBuilder.Entity<CourseIntake>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        modelBuilder.Entity<CourseIntake>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<Lead>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        modelBuilder.Entity<Lead>().HasOne<CourseIntake>().WithMany().HasForeignKey(x => new { x.CompanyId, x.IntakeId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DemoBooking>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<DemoBooking>().HasIndex(x => new { x.CompanyId, x.CounsellorId, x.StartsAt });
        modelBuilder.Entity<DemoBooking>().HasOne<Lead>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LeadId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<DemoBooking>().HasOne<CourseIntake>().WithMany().HasForeignKey(x => new { x.CompanyId, x.IntakeId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Admission>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<Admission>().HasIndex(x => new { x.CompanyId, x.LeadId }).IsUnique();
        modelBuilder.Entity<Admission>().HasOne<Lead>().WithMany().HasForeignKey(x => new { x.CompanyId, x.LeadId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Admission>().HasOne<Applicant>().WithMany().HasForeignKey(x => new { x.CompanyId, x.ApplicantId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Admission>().HasOne<CourseIntake>().WithMany().HasForeignKey(x => new { x.CompanyId, x.IntakeId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<EducationEvent>().HasIndex(x => new { x.CompanyId, x.RequestKey }).IsUnique();
        modelBuilder.Entity<EducationEvent>().HasIndex(x => new { x.CompanyId, x.LeadId, x.CreatedOn });
        modelBuilder.Entity<LeadFollowUp>().HasIndex(x => new { x.CompanyId, x.RequestKey }).IsUnique().HasFilter("\"RequestKey\" IS NOT NULL");
        modelBuilder.Entity<LeadAssignmentEvent>().HasIndex(x => new { x.CompanyId, x.LeadId, x.CreatedOn });
        modelBuilder.Entity<ImportJob>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        modelBuilder.Entity<ImportJob>().HasIndex(x => new { x.CompanyId, x.CreatedBy, x.FileHash }).IsUnique();
        modelBuilder.Entity<ImportJob>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<ImportRow>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<ImportRow>().HasIndex(x => new { x.JobId, x.Number }).IsUnique();
        modelBuilder.Entity<ImportRow>().HasOne(x => x.Job).WithMany().HasForeignKey(x => new { x.CompanyId, x.JobId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        // Existing column: no data rewrite or schema migration required.
        modelBuilder.Entity<Lead>().Property(lead => lead.UpdatedOn).IsConcurrencyToken();
        modelBuilder.Entity<AppUser>().Property(user => user.SecurityVersion).IsConcurrencyToken();
        modelBuilder.Entity<AppUser>().Property(x => x.NormalizedEmail).HasComputedColumnSql(Common.LoginIdentity.EmailSql, stored: true);
        modelBuilder.Entity<AppUser>().Property(x => x.NormalizedMobile).HasComputedColumnSql(Common.LoginIdentity.MobileSql, stored: true);
        modelBuilder.Entity<AppUser>().HasIndex(x => x.NormalizedEmail).IsUnique();
        modelBuilder.Entity<AppUser>().HasIndex(x => x.NormalizedMobile).IsUnique();
        modelBuilder.Entity<LinkCompanyUser>().HasIndex(x => new { x.CompanyId, x.UserId }).IsUnique();
        modelBuilder.Entity<AccountToken>().HasIndex(token => token.TokenHash).IsUnique();
        modelBuilder.Entity<AccountToken>().Property(token => token.TokenHash).HasMaxLength(64);
        modelBuilder.Entity<AccountToken>().Property(token => token.ConsumedOn).IsConcurrencyToken();
        modelBuilder.Entity<Applicant>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        modelBuilder.Entity<ContactPoint>().HasAlternateKey(x => new { x.CompanyId, x.Id });
        modelBuilder.Entity<Applicant>().HasIndex(x => new { x.CompanyId, x.LegacyLeadId }).IsUnique().HasFilter("\"LegacyLeadId\" IS NOT NULL");
        modelBuilder.Entity<ContactPoint>().HasIndex(x => new { x.CompanyId, x.CanonicalValue }).IsUnique().HasFilter("\"CanonicalValue\" IS NOT NULL");
        modelBuilder.Entity<Applicant>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<ContactPoint>().Property(x => x.Version).IsConcurrencyToken();
        modelBuilder.Entity<Applicant>().HasOne(x => x.MergedInto).WithMany().HasForeignKey(x => new { x.CompanyId, x.MergedIntoId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Lead>().HasOne(x => x.Applicant).WithMany().HasForeignKey(x => new { x.CompanyId, x.ApplicantId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<Lead>().HasOne(x => x.ContactPoint).WithMany().HasForeignKey(x => new { x.CompanyId, x.ContactPointId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ApplicantContact>().HasIndex(x => new { x.CompanyId, x.ApplicantId, x.ContactPointId }).IsUnique();
        modelBuilder.Entity<ApplicantContact>().HasOne(x => x.Applicant).WithMany().HasForeignKey(x => new { x.CompanyId, x.ApplicantId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ApplicantContact>().HasOne(x => x.ContactPoint).WithMany().HasForeignKey(x => new { x.CompanyId, x.ContactPointId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
        modelBuilder.Entity<ApplicantAudit>().HasOne(x => x.Applicant).WithMany().HasForeignKey(x => new { x.CompanyId, x.ApplicantId })
            .HasPrincipalKey(x => new { x.CompanyId, x.Id }).OnDelete(DeleteBehavior.Restrict);
    }

    public DbSet<Company> Companies { get; set; }
    public DbSet<FeeAccount> FeeAccounts { get; set; }
    public DbSet<FeeEntry> FeeEntries { get; set; }
    public DbSet<FeeLink> FeeLinks { get; set; }
    public DbSet<PaymentInbox> PaymentInbox { get; set; }
    public DbSet<ReminderSignal> ReminderSignals { get; set; }
    public DbSet<ReminderJob> ReminderJobs { get; set; }
    public DbSet<ReminderSettings> ReminderSettings { get; set; }
    public DbSet<BrowserPushSubscription> BrowserPushSubscriptions { get; set; }
    public DbSet<ReminderPushAttempt> ReminderPushAttempts { get; set; }
    public DbSet<ReminderAudit> ReminderAudits { get; set; }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        Features.Reminders.ReminderCapture.Stage(this);
        Features.Reporting.ReportingCapture.Capture(this, CancellationToken.None).GetAwaiter().GetResult();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        Features.Reminders.ReminderCapture.Stage(this);
        await Features.Reporting.ReportingCapture.Capture(this, cancellationToken);
        return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
    public DbSet<CourseIntake> CourseIntakes { get; set; }
    public DbSet<CaptureForm> CaptureForms { get; set; }
    public DbSet<CaptureEvent> CaptureEvents { get; set; }
    public DbSet<CaptureAudit> CaptureAudits { get; set; }
    public DbSet<DemoBooking> DemoBookings { get; set; }
    public DbSet<Admission> Admissions { get; set; }
    public DbSet<EducationEvent> EducationEvents { get; set; }
    public DbSet<LeadAssignmentEvent> LeadAssignmentEvents { get; set; }
    public DbSet<ImportJob> ImportJobs { get; set; }
    public DbSet<ImportRow> ImportRows { get; set; }
    public DbSet<DataExportAudit> DataExportAudits { get; set; }

    public DbSet<AppUser> AppUsers { get; set; }
    public DbSet<AccountToken> AccountTokens { get; set; }
    public DbSet<Applicant> Applicants { get; set; }
    public DbSet<ContactPoint> ContactPoints { get; set; }
    public DbSet<ApplicantContact> ApplicantContacts { get; set; }
    public DbSet<ApplicantAudit> ApplicantAudits { get; set; }

    public DbSet<LinkCompanyUser> LinkCompanyUsers { get; set; }

    public DbSet<Course> Courses { get; set; }

    public DbSet<LeadSource> LeadSources { get; set; }

    public DbSet<Lead> Leads { get; set; }

    public DbSet<LeadFollowUp> LeadFollowUps { get; set; }

    public DbSet<LeadStatusHistory> LeadStatusHistories { get; set; }
}
