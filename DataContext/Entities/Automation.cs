namespace FollowUpApi.DataContext.Entities;

public class AutomationRule : CompanyBaseEntity
{
    public string Flow { get; set; } = "";
    public bool Enabled { get; set; }
    public DateTime ActivatedAt { get; set; } = DateTime.UtcNow;
    public long Version { get; set; } = 1;
    public string Template { get; set; } = "";
    public string Language { get; set; } = "en";
    public string Purpose { get; set; } = "Utility";
    public Guid? CourseId { get; set; }
    public int DelayMinutes { get; set; } = 5;
    public int ReminderMinutes { get; set; } = 60;
    public int StartHour { get; set; } = 9;
    public int EndHour { get; set; } = 19;
    public string TimeZone { get; set; } = "Asia/Kolkata";
    public int DailyCap { get; set; } = 25;
    public int RecipientCap { get; set; } = 2;
    public string FeeTarget { get; set; } = "Deposit";
    public string BodyBindingsJson { get; set; } = "[]";
    public string UrlBinding { get; set; } = "";
    public string BrochureUrl { get; set; } = "";
}

public class AutomationRun : CompanyBaseEntity
{
    public Guid RuleId { get; set; }
    public long RuleVersion { get; set; }
    public Guid LeadId { get; set; }
    public Guid SourceId { get; set; }
    public long SourceVersion { get; set; }
    public string Phase { get; set; } = "";
    public DateTime TriggerAt { get; set; }
    public DateTime DueAt { get; set; }
    public Guid? CourseId { get; set; }
    public Guid? IntakeId { get; set; }
    public Guid? ConversationId { get; set; }
    public string State { get; set; } = "Scheduled";
    public string Result { get; set; } = "Waiting for eligibility check";
    public Guid? MessageId { get; set; }
    public bool IsTest { get; set; }
    public Guid? TestRequestId { get; set; }
}
