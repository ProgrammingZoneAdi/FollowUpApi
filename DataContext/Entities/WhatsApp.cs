namespace FollowUpApi.DataContext.Entities;

public class WhatsAppAccount : CompanyBaseEntity
{
    public string WabaId { get; set; } = "";
    public string PhoneId { get; set; } = "";
    public string GraphVersion { get; set; } = "";
    public string ProtectedCredentials { get; set; } = "";
    public bool Enabled { get; set; }
    public bool TestMode { get; set; } = true;
    public string TestRecipients { get; set; } = "";
    public int DailyLimit { get; set; } = 25;
    public DateTime? SyncedAt { get; set; }
    public Guid? SyncLease { get; set; }
    public DateTime? SyncLeaseUntil { get; set; }
    public DateTime? SyncRetryAt { get; set; }
    public int SyncAttempts { get; set; }
    public string Health { get; set; } = "Setup required";
    public string TemplatesJson { get; set; } = "[]";
    public long Version { get; set; } = 1;
}

// Recipient identity is independent of applicant merges and enquiry creation.
public class WhatsAppConversation : CompanyBaseEntity
{
    public string Recipient { get; set; } = "";
    public Guid? OwnerId { get; set; }
    public DateTime? LastInboundAt { get; set; }
    public bool BroadOptOut { get; set; }
    public long Version { get; set; } = 1;
}

public class WhatsAppConsent : CompanyBaseEntity
{
    public Guid ConversationId { get; set; }
    public string Purpose { get; set; } = "Service";
    public bool Granted { get; set; }
    public string Source { get; set; } = "";
    public DateTime EvidenceAt { get; set; }
}

public class WhatsAppMessage : CompanyBaseEntity
{
    public Guid? AutomationRunId { get; set; }
    public DateTime? NotBefore { get; set; }
    public Guid ConversationId { get; set; }
    public Guid? LeadId { get; set; }
    public Guid RequestKey { get; set; } = Guid.NewGuid();
    public string RequestHash { get; set; } = "";
    public string ProviderId { get; set; } = "";
    public string Direction { get; set; } = "Incoming";
    public string Kind { get; set; } = "Text";
    public string Body { get; set; } = "";
    public string ComponentsJson { get; set; } = "[]";
    public string Purpose { get; set; } = "Service";
    public string Template { get; set; } = "";
    public string Language { get; set; } = "";
    public string State { get; set; } = "Received";
    public string Result { get; set; } = "";
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public DateTime? LeaseUntil { get; set; }
    public Guid? Lease { get; set; }
    public long Version { get; set; } = 1;
}

public class WhatsAppEvent : CompanyBaseEntity
{
    public Guid? ConversationId { get; set; }
    public string EventKey { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Detail { get; set; } = "";
}
