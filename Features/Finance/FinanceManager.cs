using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Workspace;
using FollowUpApi.Features.Education;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Finance;

public sealed record FeePlan(long Version, long DepositPaise, DateTimeOffset? DueAt);
public sealed record CollectionPlan(Guid ApplicantId, Guid IntakeId, long AgreedPaise, long AdmissionVersion,
    DateTimeOffset ExpectedUpdatedOn, DateTimeOffset? DueAt);
public sealed record ManualFee(Guid RequestKey, long Version, string Kind, long AmountPaise, Guid? ReceiptId, string Method, string Reference, string Reason, DateTimeOffset OccurredAt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    CollectionPlan? Collection = null);
public sealed record LinkRequest(Guid RequestKey, long Version, long AmountPaise);
public sealed record FeeTotals(long Agreed, long Charges, long Gross, long Refunds, long Net, long Outstanding, long Credit, long DepositReceived);

public sealed class FinanceManager(AppDbContext db, ICompanyAccessService access, IConfiguration config, MerchantSettings merchants)
{
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static void Require(bool value, string message, int status = 400) { if (!value) throw new WorkspaceException(status, message); }
    public Task Lock(Guid tenant, CancellationToken ct) => new ApplicantCompatibility(db, config).LockAsync(tenant, ct);
    private async Task<Lead> Visible(Guid tenant, Guid actor, Guid lead, CancellationToken ct)
    {
        var a = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin", "Counsellor", "Staff"], ct);
        Require(a.Status == CompanyAccessStatus.Granted, "Finance access denied.", 403);
        return await db.Leads.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.Id == lead && !x.IsDeleted && (a.Role == "Owner" || a.Role == "Admin" || x.AssignedToUserId == actor), ct)
            ?? throw new WorkspaceException(404, "Enquiry not found.");
    }
    private async Task Permit(Guid tenant, Guid actor, string capability, CancellationToken ct)
        => Require(await access.HasCapabilityAsync(tenant, actor, capability, ct), "You do not have permission for this finance action.", 403);
    public static FeeTotals Totals(FeeAccount a, IEnumerable<FeeEntry> entries)
    {
        var rows = entries.ToArray();
        var charges = checked(a.AgreedPaise + rows.Where(x => x.Kind == "Charge" || x.Kind == "Credit").Sum(x => x.Kind == "Credit" ? -x.AmountPaise : x.AmountPaise));
        var gross = rows.Where(x => x.Kind == "Receipt").Sum(x => x.AmountPaise);
        var refunds = rows.Where(x => x.Kind == "Refund").Sum(x => x.AmountPaise);
        var net = checked(gross - refunds);
        return new(a.AgreedPaise, charges, gross, refunds, net, Math.Max(0, charges - net), Math.Max(0, net - charges), Math.Min(a.DepositPaise, net));
    }
    public void Audit(FeeAccount a, Guid? actor, string description, string origin)
        => db.EducationEvents.Add(new EducationEvent { CompanyId = a.CompanyId, LeadId = a.LeadId, EntityId = a.Id, Version = a.Version, Kind = "Finance", CreatedBy = actor, RequestKey = Guid.NewGuid(), Description = origin + ": " + description });
    public async Task<object> Workspace(Guid tenant, Guid actor, string? search, string? state, int page, CancellationToken ct)
    {
        var permission = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin", "Counsellor", "Staff"], ct);
        Require(permission.Status == CompanyAccessStatus.Granted, "Finance access denied.", 403);
        search = (search ?? "").Trim(); state ??= "outstanding";
        Require(search.Length <= 120 && page is >= 1 and <= 100000, "Use a search up to 120 characters and a positive page number.");
        Require(state is "all" or "outstanding" or "settled", "Choose All, Outstanding or Settled.");
        var manager = permission.Role is "Owner" or "Admin";
        await using var snapshot = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        var realEntries = db.FeeEntries.AsNoTracking().Where(x => x.CompanyId == tenant && x.Mode != "test");
        var query = from account in db.FeeAccounts.AsNoTracking()
                    join lead in db.Leads.AsNoTracking() on account.LeadId equals lead.Id
                    where account.CompanyId == tenant && lead.CompanyId == tenant && !lead.IsDeleted
                        && (manager || lead.AssignedToUserId == actor)
                        && (search == "" || lead.LeadName.ToLower().Contains(search.ToLower()))
                    select new {
                        account.Id, account.LeadId, student = lead.LeadName, account.AgreedPaise, account.DepositPaise, account.DueAt,
                        net = realEntries.Where(x => x.FeeAccountId == account.Id && (x.Kind == "Receipt" || x.Kind == "Refund"))
                            .Sum(x => (long?)(x.Kind == "Refund" ? -x.AmountPaise : x.AmountPaise)) ?? 0,
                        charges = account.AgreedPaise + (realEntries.Where(x => x.FeeAccountId == account.Id && (x.Kind == "Charge" || x.Kind == "Credit"))
                            .Sum(x => (long?)(x.Kind == "Credit" ? -x.AmountPaise : x.AmountPaise)) ?? 0)
                    };
        if (state == "outstanding") query = query.Where(x => x.charges > x.net);
        if (state == "settled") query = query.Where(x => x.charges <= x.net);
        var total = await query.CountAsync(ct);
        const int pageSize = 20;
        var rows = await query.OrderBy(x => x.DueAt == null).ThenBy(x => x.DueAt).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        await snapshot.CommitAsync(ct);
        return new { total, page, pageSize, pages = Math.Max(1, (total + pageSize - 1) / pageSize),
            scope = manager ? "Active enquiries in this institute" : "Your assigned active enquiries",
            definition = "Real ledger entries only; sandbox payments excluded. Open an enquiry for receipts, corrections and separate admission status.",
            items = rows.Select(x => new { x.LeadId, x.student, agreed = x.AgreedPaise, x.net,
                depositReceived = Math.Min(x.DepositPaise, x.net), outstanding = Math.Max(0, x.charges - x.net),
                credit = Math.Max(0, x.net - x.charges), x.DueAt }) };
    }
    public async Task<object> View(Guid tenant, Guid actor, Guid lead, CancellationToken ct)
    {
        var student = await Visible(tenant, actor, lead, ct);
        var admission = await db.Admissions.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead, ct);
        var a = await db.FeeAccounts.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead, ct);
        var entries = a == null ? [] : await db.FeeEntries.AsNoTracking().Where(x => x.CompanyId == tenant && x.FeeAccountId == a.Id).OrderByDescending(x => x.OccurredAt).ThenBy(x => x.Id).ToListAsync(ct);
        var actorIds = entries.Where(x => x.CreatedBy.HasValue).Select(x => x.CreatedBy!.Value).Distinct().ToArray();
        var actors = await db.AppUsers.Where(x => actorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var setup = "Razorpay merchant not configured"; var ready = false; var mode = "test";
        try { var merchant = merchants.Get(tenant); mode = merchant.Mode; setup = mode == "test" ? "Test credentials configured; provider verification remains separate." : "Live collection enabled by operator verification gates. Receipts still require captured-payment reconciliation."; ready = true; } catch (WorkspaceException ex) { setup = ex.Message; }
        return new { student = student.LeadName, admission, account = a, totals = a == null ? null : Totals(a, entries.Where(x => x.Mode != "test")),
            testTotals = a == null ? null : Totals(a, entries.Where(x => x.Mode == "test")), entries, actors,
            links = await db.FeeLinks.AsNoTracking().Where(x => x.CompanyId == tenant && a != null && x.FeeAccountId == a.Id).OrderByDescending(x => x.CreatedOn).Take(100).Select(x => new { x.Id, x.AmountPaise, x.Url, x.State, x.Result, x.CreatedOn, x.Mode }).ToListAsync(ct),
            collect = await access.HasCapabilityAsync(tenant, actor, "finance.collect", ct), adjust = await access.HasCapabilityAsync(tenant, actor, "finance.adjust", ct), ready, setup, mode,
            allocation = "Receipts are allocated only to this admission, deposit first then remaining fees. Test-provider receipts are labelled and must not be treated as real money." };
    }
    public async Task<object> Plan(Guid tenant, Guid actor, Guid lead, FeePlan r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        await Permit(tenant, actor, "finance.collect", ct); await Visible(tenant, actor, lead, ct);
        var admission = await db.Admissions.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead && !x.IsDeleted, ct) ?? throw new WorkspaceException(400, "Create a pending admission/fee commitment in Demos & admission first.");
        var a = await db.FeeAccounts.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.AdmissionId == admission.Id, ct);
        Require((a?.Version ?? 0) == r.Version, "Fee plan changed. Refresh before editing.", 409);
        Require(r.DepositPaise >= 0 && r.DepositPaise <= admission.AgreedFeePaise, "Deposit must be between zero and agreed fee.");
        if (a == null) { a = new FeeAccount { CompanyId = tenant, AdmissionId = admission.Id, LeadId = lead, AgreedPaise = admission.AgreedFeePaise, CreatedBy = actor }; db.Add(a); }
        else a.Version++;
        a.DepositPaise = r.DepositPaise; a.DueAt = r.DueAt?.UtcDateTime;
        Audit(a, actor, "Fee/deposit plan saved; no money collected.", "Manual");
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { a.Id, a.Version };
    }
    public async Task<object> Manual(Guid tenant, Guid actor, Guid lead, ManualFee r, CancellationToken ct)
    {
        if (r.Kind == "Collect") return await Collect(tenant, actor, lead, r, ct);
        Require(r.Collection == null, "Unexpected collection details.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        await Permit(tenant, actor, r.Kind == "Receipt" ? "finance.collect" : "finance.adjust", ct); await Visible(tenant, actor, lead, ct);
        var a = await db.FeeAccounts.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead, ct) ?? throw new WorkspaceException(400, "Save the fee plan first.");
        Require(r.RequestKey != Guid.Empty && r.Kind is "Receipt" or "Refund" or "Charge" or "Credit", "Choose a valid ledger operation and request key.");
        var hash = Hash(JsonSerializer.Serialize(new { lead, r })); var key = "manual:" + r.RequestKey;
        var prior = await db.FeeEntries.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.UniqueKey == key, ct);
        if (prior != null) { Require(prior.RequestHash == hash, "Request key was used for different details.", 409); return new { prior.Id, replayed = true }; }
        Require(a.Version == r.Version, "Ledger changed. Refresh and review before recording.", 409);
        ValidateEntry(r);
        var rows = await db.FeeEntries.Where(x => x.CompanyId == tenant && x.FeeAccountId == a.Id).ToListAsync(ct);
        AddEntry(tenant, actor, a, r, rows, key, hash, out var entry);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { entry.Id, a.Version };
    }
    private static void ValidateEntry(ManualFee r)
    {
        Require(r.AmountPaise is > 0 and <= 10000000000, "Amount must be positive INR paise, at most 10 crore rupees.");
        Require(r.Method is "Cash" or "Bank" && !string.IsNullOrWhiteSpace(r.Reference) && r.Reference.Length <= 120 && !string.IsNullOrWhiteSpace(r.Reason) && r.Reason.Length <= 500, "Provide cash/bank method, reference and reason.");
        Require(r.OccurredAt <= DateTimeOffset.UtcNow.AddMinutes(1) && r.OccurredAt >= DateTimeOffset.UtcNow.AddYears(-20), "Choose a valid receipt/correction date, not a future date.");
    }
    private void AddEntry(Guid tenant, Guid actor, FeeAccount a, ManualFee r, List<FeeEntry> rows, string key, string hash, out FeeEntry entry)
    {
        if (r.Kind == "Refund")
        {
            var receipt = rows.SingleOrDefault(x => x.Id == r.ReceiptId && x.Kind == "Receipt" && x.Evidence == "Manual");
            Require(receipt != null, "Manual refund must reference a manual receipt. Provider refunds are reconciled from Razorpay.");
            Require(r.AmountPaise <= receipt!.AmountPaise - rows.Where(x => x.Kind == "Refund" && x.ReceiptId == receipt.Id).Sum(x => x.AmountPaise), "Refund exceeds remaining receipt amount.");
        }
        else Require(r.ReceiptId == null, "Receipt reference only applies to refunds.");
        if (r.Kind == "Credit") Require(r.AmountPaise <= Totals(a, rows).Charges, "Credit exceeds total charges.");
        entry = new FeeEntry { CompanyId = tenant, FeeAccountId = a.Id, ReceiptId = r.ReceiptId, Kind = r.Kind, AmountPaise = r.AmountPaise, CreatedBy = actor,
            Method = r.Method, Reference = r.Reference.Trim(), Reason = r.Reason.Trim(), OccurredAt = r.OccurredAt.UtcDateTime, UniqueKey = key, RequestHash = hash };
        db.Add(entry); a.Version++; Audit(a, actor, r.Kind + " INR " + (r.AmountPaise / 100m).ToString("0.00") + " · " + r.Reason, "Manual evidence");
    }
    private async Task<object> Collect(Guid tenant, Guid actor, Guid lead, ManualFee r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await Lock(tenant, ct);
        await Permit(tenant, actor, "finance.collect", ct);
        var student = await Visible(tenant, actor, lead, ct);
        var plan = r.Collection ?? throw new WorkspaceException(400, "Review the fee details.");
        Require(r.RequestKey != Guid.Empty && r.ReceiptId == null && r.AmountPaise >= 0, "Invalid collection.");
        var hash = Hash(JsonSerializer.Serialize(new { lead, actor, r }));
        var prior = await db.EducationEvents.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.RequestKey == r.RequestKey, ct);
        if (prior != null)
        {
            Require(prior.RequestHash == hash && prior.CreatedBy == actor && prior.LeadId == lead, "Request key already used.", 409);
            return JsonSerializer.Deserialize<JsonElement>(prior.ResultJson);
        }
        var key = "manual:" + r.RequestKey;
        Require(!await db.FeeEntries.AnyAsync(x => x.CompanyId == tenant && x.UniqueKey == key, ct), "Receipt key already used.", 409);
        var admission = await db.Admissions.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead && !x.IsDeleted, ct);
        var account = await db.FeeAccounts.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead, ct);
        Require((account?.Version ?? 0) == r.Version && (admission?.Version ?? 0) == plan.AdmissionVersion &&
            LeadSchedule.VersionMatches(plan.ExpectedUpdatedOn.UtcDateTime, student.UpdatedOn ?? student.CreatedOn),
            "Enquiry or fees changed. Refresh and review the balance.", 409);
        Require(plan.ApplicantId == student.ApplicantId && plan.AgreedPaise is > 0 and <= 10000000000, "Review applicant and total fees.");
        if (r.AmountPaise > 0) ValidateEntry(r);
        if (admission == null)
        {
            Require(account == null && student.Status is not ("Lost" or "Won"), "Review the closed enquiry or previous admission first.", 409);
            Require(student.IntakeId == null || student.IntakeId == plan.IntakeId, "Review the selected intake.", 409);
            student.IntakeId = plan.IntakeId;
            var education = new EducationManager(db, access, config);
            admission = (Admission)await education.SaveAdmission(tenant, actor, lead,
                new AdmissionWrite(Guid.NewGuid(), plan.ApplicantId, plan.IntakeId, plan.AgreedPaise, false, null, 0), ct);
        }
        Require(admission.ApplicantId == plan.ApplicantId && admission.IntakeId == plan.IntakeId &&
            admission.AgreedFeePaise == plan.AgreedPaise, "Existing commitment differs. Review admission first.", 409);
        if (account == null)
        {
            account = new FeeAccount { CompanyId = tenant, LeadId = lead, AdmissionId = admission.Id,
                AgreedPaise = admission.AgreedFeePaise, CreatedBy = actor };
            db.Add(account);
        }
        else
        {
            Require(account.AdmissionId == admission.Id && account.AgreedPaise == plan.AgreedPaise, "Review ledger binding.", 409);
            Require(r.AmountPaise > 0 || account.DueAt != plan.DueAt?.UtcDateTime, "Enter an amount or change the due date.");
            if (r.AmountPaise == 0) account.Version++;
        }
        var rows = await db.FeeEntries.Where(x => x.CompanyId == tenant && x.FeeAccountId == account.Id && x.Mode != "test").ToListAsync(ct);
        var balance = Totals(account, rows).Outstanding;
        Require(r.AmountPaise <= balance, "Amount exceeds outstanding fees.");
        account.DueAt = balance == r.AmountPaise ? null : plan.DueAt?.UtcDateTime;
        if (r.AmountPaise > 0)
            AddEntry(tenant, actor, account, r with { Kind = "Receipt" }, rows, key, hash, out _);
        var result = new { account.Id, account.Version, outstanding = balance - r.AmountPaise };
        db.EducationEvents.Add(new EducationEvent { CompanyId = tenant, LeadId = lead, EntityId = account.Id,
            Version = account.Version, CreatedBy = actor, Kind = "Finance", RequestKey = r.RequestKey,
            RequestHash = hash, ResultJson = JsonSerializer.Serialize(result),
            Description = "Fee plan saved · due " + (account.DueAt?.ToString("u") ?? "not scheduled") });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }
    public async Task<object> Link(Guid tenant, Guid actor, Guid lead, LinkRequest r, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        await Permit(tenant, actor, "finance.collect", ct); await Visible(tenant, actor, lead, ct);
        var m = merchants.Get(tenant);
        var a = await db.FeeAccounts.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.LeadId == lead, ct) ?? throw new WorkspaceException(400, "Save fee plan first.");
        Require(r.RequestKey != Guid.Empty, "Request key required.");
        var prior = await db.FeeLinks.SingleOrDefaultAsync(x => x.CompanyId == tenant && x.RequestKey == r.RequestKey, ct);
        if (prior != null) { Require(prior.FeeAccountId == a.Id && prior.AmountPaise == r.AmountPaise, "Conflicting link request.", 409); return new { prior.Id, prior.State }; }
        Require(a.Version == r.Version, "Ledger changed. Refresh before creating link.", 409);
        var totals = Totals(a, await db.FeeEntries.Where(x => x.CompanyId == tenant && x.FeeAccountId == a.Id && (m.Mode == "test" ? x.Mode == "test" : x.Mode != "test")).ToListAsync(ct));
        Require(r.AmountPaise >= 100 && r.AmountPaise <= totals.Outstanding, "Link must be at least INR 1 and not exceed outstanding balance.");
        Require(!await db.FeeLinks.AnyAsync(x => x.CompanyId == tenant && x.FeeAccountId == a.Id && x.Mode == m.Mode && x.State != "Cancelled" && x.State != "Expired" && x.State != "Paid", ct), "An active or uncertain link already exists. Reconcile it before creating another.", 409);
        var link = new FeeLink { CompanyId = tenant, FeeAccountId = a.Id, RequestKey = r.RequestKey, Merchant = m.AccountId, Mode = m.Mode, AmountPaise = r.AmountPaise, CreatedBy = actor };
        db.Add(link); Audit(a, actor, m.Mode + " payment link queued; no collection recorded.", "Application");
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { link.Id, link.State };
    }
    public async Task<object> Reminder(Guid tenant, Guid actor, Guid lead, long version, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct); await Lock(tenant, ct);
        await Permit(tenant, actor, "finance.collect", ct); await Visible(tenant, actor, lead, ct);
        var a = await db.FeeAccounts.SingleAsync(x => x.CompanyId == tenant && x.LeadId == lead, ct);
        Require(a.Version == version, "Fee plan changed. Refresh.", 409);
        Require(Totals(a, await db.FeeEntries.Where(x => x.CompanyId == tenant && x.FeeAccountId == a.Id && x.Mode != "test").ToListAsync(ct)).Outstanding > 0, "No outstanding fee.");
        if (!await db.ReminderJobs.AnyAsync(x => x.CompanyId == tenant && x.SourceKind == "Payment" && x.SourceId == a.Id && x.State != "Cancelled" && x.RecipientId == actor, ct))
            db.Add(new ReminderJob { CompanyId = tenant, LeadId = lead, SourceKind = "Payment", SourceId = a.Id, SourceVersion = a.Version, RecipientId = actor, Purpose = "Fee due", DueAt = a.DueAt ?? DateTime.UtcNow });
        Audit(a, actor, "Internal fee reminder requested; not a message to the student.", "Manual");
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return new { message = "Internal notification queued. No SMS or WhatsApp was sent." };
    }
}
