namespace FollowUpApi.DataContext.Entities;

public class CourseIntake : CompanyBaseEntity
{
    public Guid CourseId { get; set; }
    public string Name { get; set; } = "";
    public DateOnly StartsOn { get; set; }
    public DateOnly? EndsOn { get; set; }
    public string State { get; set; } = "Active";
    public int DemoCapacity { get; set; } = 1;
    public long Version { get; set; } = 1;
}

public class DemoBooking : CompanyBaseEntity
{
    public Guid LeadId { get; set; }
    public Guid CourseId { get; set; }
    public Guid IntakeId { get; set; }
    public Guid CounsellorId { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string Location { get; set; } = "";
    public string Outcome { get; set; } = "Booked";
    public long Version { get; set; } = 1;
}

public class Admission : CompanyBaseEntity
{
    public Guid? OriginalApplicantId { get; set; }
    public Guid LeadId { get; set; }
    public Guid ApplicantId { get; set; }
    public Guid CourseId { get; set; }
    public Guid IntakeId { get; set; }
    public long AgreedFeePaise { get; set; }
    public string Currency { get; set; } = "INR";
    public string State { get; set; } = "Pending";
    public DateOnly? AdmissionDate { get; set; }
    public Guid? ConfirmedBy { get; set; }
    public DateTime? ConfirmedOn { get; set; }
    public long Version { get; set; } = 1;
}

// Immutable event and retry receipt. Feature 08 consumes versioned booking snapshots;
// no reminder is sent by Feature 07.
public class EducationEvent : CompanyBaseEntity
{
    public Guid? LeadId { get; set; }
    public Guid EntityId { get; set; }
    public long Version { get; set; }
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    public string BeforeJson { get; set; } = "";
    public string AfterJson { get; set; } = "";
    public Guid RequestKey { get; set; }
    public string RequestHash { get; set; } = "";
    public string ResultJson { get; set; } = "";
}
