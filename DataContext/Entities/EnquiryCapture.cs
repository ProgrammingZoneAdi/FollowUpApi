namespace FollowUpApi.DataContext.Entities;

public sealed class CaptureForm : CompanyBaseEntity
{
    public string PublicKey { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string BrandName { get; set; } = "";
    public string ConsentText { get; set; } = "";
    public string Campaign { get; set; } = "";
    public Guid SourceId { get; set; }
    public string CourseIdsJson { get; set; } = "[]";
    public bool AllowIntake { get; set; } = true;
    public bool AllowEmail { get; set; }
    public bool AllowWhatsApp { get; set; }
    public bool Active { get; set; }
    public long Version { get; set; } = 1;
    public string AssignmentJson { get; set; } = "[]";
}

public sealed class CaptureEvent : CompanyBaseEntity
{
    public Guid FormId { get; set; }
    public Guid EventKey { get; set; }
    public string PayloadHash { get; set; } = "";
    public string OriginalJson { get; set; } = "";
    public string EffectiveJson { get; set; } = "";
    public string State { get; set; } = "Received";
    public string Result { get; set; } = "";
    public Guid? LeadId { get; set; }
    public Guid SourceId { get; set; }
    public string OriginalSource { get; set; } = "";
    public string Campaign { get; set; } = "";
    public string ConsentText { get; set; } = "";
    public bool ContactPermission { get; set; }
    public bool WhatsAppPermission { get; set; }
    public string WhatsAppConsentText { get; set; } = "";
    public string WhatsAppRecipient { get; set; } = "";
    public string WhatsAppResult { get; set; } = "Not requested";
    public DateTime? ConsentRecordedOn { get; set; }
    public long FormVersion { get; set; }
    public long Version { get; set; } = 1;
    public Guid? AssignedUserId { get; set; }
    public string AssignmentRule { get; set; } = "";
}

public sealed class CaptureAudit : CompanyBaseEntity
{
    public Guid? EventId { get; set; }
    public Guid FormId { get; set; }
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
}
