namespace FollowUpApi.DataContext.Entities;

public class ReminderSignal : CompanyBaseEntity
{
    public string SourceKind { get; set; } = "";
    public Guid SourceId { get; set; }
    public long SourceVersion { get; set; }
    public DateTime? ProcessedOn { get; set; }
}

// Also the durable in-app notification/history record. No customer PII in push payloads.
public class ReminderJob : CompanyBaseEntity
{
    public Guid LeadId { get; set; }
    public string SourceKind { get; set; } = "";
    public Guid SourceId { get; set; }
    public long SourceVersion { get; set; }
    public string Purpose { get; set; } = "";
    public Guid RecipientId { get; set; }
    public DateTime DueAt { get; set; }
    public DateTime? SnoozedUntil { get; set; }
    public string State { get; set; } = "Pending";
    public int Attempts { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public long Version { get; set; } = 1;
    public int Generation { get; set; } = 1;
    public DateTime? DeliveredOn { get; set; }
    public DateTime? ReadOn { get; set; }
    public string Result { get; set; } = "Queued";
}

public class ReminderSettings : CompanyBaseEntity
{
    public int StartHour { get; set; } = 9;
    public int EndHour { get; set; } = 18;
    public int DaysMask { get; set; } = 126; // Monday–Saturday, Sunday bit 0.
    public int DemoLeadMinutes { get; set; } = 30;
    public int EscalateAfterMinutes { get; set; } = 1440;
    public bool EscalationsEnabled { get; set; } = true;
    public long Version { get; set; } = 1;
}

public class BrowserPushSubscription : CompanyBaseEntity
{
    public Guid UserId { get; set; }
    public long SecurityVersion { get; set; }
    public string EndpointHash { get; set; } = "";
    public string ProtectedJson { get; set; } = "";
    public bool Active { get; set; } = true;
}

public class ReminderPushAttempt : CompanyBaseEntity
{
    public Guid JobId { get; set; }
    public Guid SubscriptionId { get; set; }
    public int Generation { get; set; }
    public string State { get; set; } = "Pending";
    public int Attempts { get; set; }
    public DateTime DueAt { get; set; }
    public Guid? LeaseId { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public string ReceiptHash { get; set; } = "";
    public string ProtectedReceipt { get; set; } = "";
    public DateTime ReceiptExpiresOn { get; set; }
    public string Result { get; set; } = "Queued";
    public DateTime? AcceptedOn { get; set; }
    public DateTime? DisplayedOn { get; set; }
}

public class ReminderAudit : CompanyBaseEntity
{
    public Guid? JobId { get; set; }
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
}
