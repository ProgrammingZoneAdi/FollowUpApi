namespace FollowUpApi.DataContext.Entities;

public class FeeAccount : CompanyBaseEntity
{
    public Guid AdmissionId { get; set; }
    public Guid LeadId { get; set; }
    public long AgreedPaise { get; set; }
    public long DepositPaise { get; set; }
    public DateTime? DueAt { get; set; }
    public long Version { get; set; } = 1;
}

// Append-only ledger. Refunds reference a positive receipt; adjustments never edit history.
public class FeeEntry : CompanyBaseEntity
{
    public Guid FeeAccountId { get; set; }
    public Guid? ReceiptId { get; set; }
    public string Kind { get; set; } = "Receipt";
    public long AmountPaise { get; set; }
    public string Evidence { get; set; } = "Manual";
    public string Mode { get; set; } = "manual";
    public string Merchant { get; set; } = "";
    public string Method { get; set; } = "";
    public string Reference { get; set; } = "";
    public string Reason { get; set; } = "";
    public DateTime OccurredAt { get; set; }
    public string UniqueKey { get; set; } = "";
    public string RequestHash { get; set; } = "";
    public string ProviderOrderId { get; set; } = "";
}

public class FeeLink : CompanyBaseEntity
{
    public Guid FeeAccountId { get; set; }
    public Guid RequestKey { get; set; }
    public string Merchant { get; set; } = "";
    public string Mode { get; set; } = "test";
    public long AmountPaise { get; set; }
    public string ProviderId { get; set; } = "";
    public string OrderId { get; set; } = "";
    public string Url { get; set; } = "";
    public string State { get; set; } = "Queued";
    public string Result { get; set; } = "Waiting for provider";
    public Guid? Lease { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime NextAttempt { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
}

public class PaymentInbox : CompanyBaseEntity
{
    public string Mode { get; set; } = "test";
    public string Merchant { get; set; } = "";
    public string EventId { get; set; } = "";
    public string Hash { get; set; } = "";
    public string Body { get; set; } = "";
    public string State { get; set; } = "Pending";
    public string Result { get; set; } = "Awaiting reconciliation";
    public Guid? Lease { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public DateTime NextAttempt { get; set; } = DateTime.UtcNow;
    public int Attempts { get; set; }
}
