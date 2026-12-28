using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.CompanyManagement;
using FollowUpApi.Features.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Text.Json;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.WhatsApp;
using Microsoft.AspNetCore.DataProtection;
using FollowUpApi.Features.Workspace;
using FollowUpApi.Features.Leads;
using FollowUpApi.Features.Education;

var count = 0;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); count++; }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").Build();
var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (cs.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Local synthetic databases only");
var name = "followup_repairs_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
cs.Database = "postgres";
await using (var admin = new NpgsqlConnection(cs.ConnectionString)) {
    await admin.OpenAsync(); await using var cmd = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin); await cmd.ExecuteNonQueryAsync();
}
cs.Database = name;
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db = new AppDbContext(options);
await db.Database.MigrateAsync();
Console.WriteLine("Synthetic QA database retained: " + name);
var hasher = new PasswordHasher<AppUser>();
async Task<bool> Onboard(string email, string mobile) {
    await using var own = new AppDbContext(options);
    var manager = new CompanyManager(own, hasher, NullLogger<CompanyManager>.Instance, new CompanyAccessService(own));
    return (await manager.OnboardCompanyAsync(new CompanyOnboardRequest { CompanyName = "Race " + Guid.NewGuid(), OwnerName = "Synthetic Owner", Email = email, Mobile = mobile, Password = "Synthetic-Test42!" })).Success;
}
var race = await Task.WhenAll(Onboard(" Race@example.invalid ", "9876543210"), Onboard("RACE@example.invalid", "+91 98765 43210"));
Check(race.Count(x => x) == 1 && await db.AppUsers.CountAsync() == 1 && await db.Companies.CountAsync() == 1, "F01 concurrent normalized onboarding leaves one account/company");
var user = await db.AppUsers.SingleAsync();
Check(user.NormalizedEmail == "race@example.invalid" && user.NormalizedMobile == "919876543210", "F01 database and application normalization agree");
user.IsDeleted = true; await db.SaveChangesAsync();
Check(!await Onboard("race@example.invalid", "00919876543210"), "F01 deleted identities remain reserved");
user.IsDeleted = false; await db.SaveChangesAsync();
var company = await db.Companies.SingleAsync();
var raw = AccountSecurity.NewToken();
db.AccountTokens.Add(new AccountToken { TokenHash = AccountSecurity.Hash(raw), Purpose = "Invite", CompanyId = company.Id, InvitedBy = user.Id, Name = "Race invitation", Email = "invite@example.invalid", Mobile = "919123456780", Role = "Staff", ExpiresOn = DateTime.UtcNow.AddHours(1) });
await db.SaveChangesAsync();
async Task<bool> Accept() {
    await using var own = new AppDbContext(options);
    var delivery = new RecoveryDelivery(new ConfigurationBuilder().Build(), new QaEnvironment());
    return (await new AccountRecoveryManager(own, hasher, new CompanyAccessService(own), delivery).AcceptAsync(new RedeemAccountTokenRequest(raw, "Synthetic-Test42!"), default)).Success;
}
await Task.WhenAll(Accept(), Onboard(" INVITE@example.invalid ", "9123456780"));
Check(await db.AppUsers.CountAsync(x => x.NormalizedEmail == "invite@example.invalid") == 1, "F01 invitation/onboarding race leaves one identity");
var link = await db.LinkCompanyUsers.FirstAsync();
await using (var duplicate = new AppDbContext(options)) {
    duplicate.Add(new LinkCompanyUser { CompanyId = link.CompanyId, UserId = link.UserId, IsDeleted = true });
    try { await duplicate.SaveChangesAsync(); throw new Exception("Duplicate membership accepted"); }
    catch (DbUpdateException ex) when (DatabaseConflict.IsUniqueViolation(ex)) { Check(true, "F01 membership uniqueness includes deleted rows"); }
}
var applicant = new Applicant { CompanyId = company.Id, Name = "Synthetic Student" };
var course = new Course { CompanyId = company.Id, CourseName = "Repair tests" };
var intake = new CourseIntake { CompanyId = company.Id, CourseId = course.Id, Name = "QA", StartsOn = DateOnly.FromDateTime(DateTime.UtcNow) };
var lead = new Lead { CompanyId = company.Id, ApplicantId = applicant.Id, CourseId = course.Id, IntakeId = intake.Id, LeadName = applicant.Name, AssignedToUserId = user.Id };
var admission = new Admission { CompanyId = company.Id, LeadId = lead.Id, ApplicantId = applicant.Id, CourseId = course.Id, IntakeId = intake.Id, AgreedFeePaise = 2000000 };
db.AddRange(applicant, course, intake, lead, admission); await db.SaveChangesAsync();
FinanceManager Finance(AppDbContext d) => new(d, new CompanyAccessService(d), config, new MerchantSettings(config));
OperationRecovery Recovery(AppDbContext d) => new(d, new CompanyAccessService(d), config,
    new WhatsAppManager(d, new CompanyAccessService(d), config, new CloudSecrets(new EphemeralDataProtectionProvider()), new NoNetworkCloud()), Finance(d));
await Finance(db).Plan(company.Id, user.Id, lead.Id, new FeePlan(0, 100000, null), default);
var account = await db.FeeAccounts.SingleAsync();
var payment = new ManualFee(Guid.NewGuid(), account.Version, "Receipt", 100000, null, "Cash", "QA-token", "Synthetic token", DateTimeOffset.UtcNow);
var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
var prepared = (PendingOperation)await Recovery(db).Prepare(company.Id, user.Id, "manual", lead.Id, JsonSerializer.SerializeToElement(payment, json), default);
// Commit the business operation but deliberately lose the resolve response/save. New context simulates reload.
await Finance(db).Manual(company.Id, user.Id, lead.Id, payment, default);
await using (var reload = new AppDbContext(options)) {
    var result = (PendingOperation)await Recovery(reload).Resolve(company.Id, user.Id, prepared.Id, false, default);
    Check(result.State == "Confirmed" && await reload.FeeEntries.CountAsync() == 1, "F02 dropped receipt response reconciles once after reload");
    try { await Recovery(reload).Prepare(company.Id, user.Id, "manual", lead.Id, JsonSerializer.SerializeToElement(payment with { AmountPaise = 200000 }, json), default); throw new Exception("Changed payload accepted"); }
    catch (WorkspaceException ex) when (ex.Status == 409) { Check(true, "F02 changed payload cannot replace unresolved operation"); }
    await Recovery(reload).Resolve(company.Id, user.Id, prepared.Id, true, default);
}
db.ChangeTracker.Clear(); account = await db.FeeAccounts.SingleAsync();
var second = (PendingOperation)await Recovery(db).Prepare(company.Id, user.Id, "manual", lead.Id, JsonSerializer.SerializeToElement(payment with { RequestKey = Guid.NewGuid(), Version = account.Version }, json), default);
await Recovery(db).Resolve(company.Id, user.Id, second.Id, false, default);
Check(await db.FeeEntries.CountAsync() == 2 && FinanceManager.Totals(account, await db.FeeEntries.ToListAsync()).Net == 200000, "F02 later intentional payment remains possible with exact ledger total");
var waAccount = new WhatsAppAccount { CompanyId = company.Id, WabaId = "QA", PhoneId = "QA", Enabled = true, SyncedAt = DateTime.UtcNow, TestRecipients = "919876543210" };
var conversation = new WhatsAppConversation { CompanyId = company.Id, Recipient = "919876543210", OwnerId = user.Id, LastInboundAt = DateTime.UtcNow };
db.AddRange(waAccount, conversation, new WhatsAppConsent { CompanyId = company.Id, ConversationId = conversation.Id, Purpose = "Service", Granted = true, EvidenceAt = DateTime.UtcNow }); await db.SaveChangesAsync();
var message = new MessageDraft(Guid.NewGuid(), null, "Synthetic reply", "Service", "", "");
var queued = (PendingOperation)await Recovery(db).Prepare(company.Id, user.Id, "message", conversation.Id, JsonSerializer.SerializeToElement(message, json), default);
await new WhatsAppManager(db, new CompanyAccessService(db), config, new CloudSecrets(new EphemeralDataProtectionProvider()), new NoNetworkCloud()).Queue(company.Id, user.Id, conversation.Id, message, default);
await using (var reload = new AppDbContext(options)) {
    await Recovery(reload).Resolve(company.Id, user.Id, queued.Id, false, default);
    Check(await reload.WhatsAppMessages.CountAsync() == 1, "F02 queue response loss and reopen keep one message");
    try { await Recovery(reload).Resolve(Guid.NewGuid(), user.Id, queued.Id, false, default); throw new Exception("Foreign operation exposed"); }
    catch (WorkspaceException ex) when (ex.Status == 404) { Check(true, "F02 recovery identity is tenant scoped"); }
}
db.ChangeTracker.Clear();
var targetApplicant = new Applicant { CompanyId = company.Id, Name = "Verified canonical student" };
db.Add(targetApplicant); await db.SaveChangesAsync();
var sourceApplicant = await db.Applicants.SingleAsync(x => x.Id == applicant.Id);
var merge = await new ApplicantManager(db, new CompanyAccessService(db), config).DecideAsync(company.Id, applicant.Id, user.Id,
    new ApplicantDecisionRequest(targetApplicant.Id, sourceApplicant.Version, targetApplicant.Version, "Verified same student in isolated test", true), true, default);
Check(merge.Success, "F03 same-person merge with pending admission and token succeeds");
db.ChangeTracker.Clear(); var mergedAdmission = await db.Admissions.SingleAsync(x => x.Id == admission.Id);
Check(mergedAdmission.ApplicantId == targetApplicant.Id && mergedAdmission.OriginalApplicantId == applicant.Id, "F03 current admission identity follows merge while original retained");
await new EducationManager(db, new CompanyAccessService(db), config).SaveAdmission(company.Id, user.Id, lead.Id,
    new AdmissionWrite(Guid.NewGuid(), targetApplicant.Id, intake.Id, 2000000, true, DateOnly.FromDateTime(DateTime.UtcNow), mergedAdmission.Version), default);
Check(await db.Admissions.AnyAsync(x => x.Id == admission.Id && x.State == "Confirmed") && await db.FeeEntries.SumAsync(x => x.AmountPaise) == 200000, "F03 merged pending ledger confirms without changing money");
var groupA = new DemoBooking { LeadId = Guid.NewGuid(), IntakeId = intake.Id, CounsellorId = user.Id, StartsAt = DateTime.UtcNow.AddDays(1), Location = "QA Room" };
groupA.EndsAt = groupA.StartsAt.AddHours(1);
var groupB = new DemoBooking { LeadId = Guid.NewGuid(), IntakeId = intake.Id, CounsellorId = user.Id, StartsAt = groupA.StartsAt, EndsAt = groupA.EndsAt, Location = groupA.Location };
DemoSchedulePolicy.Validate(groupA, [groupB], 2); Check(true, "F04 compatible group transfer within capacity accepted");
try { DemoSchedulePolicy.Validate(groupA, [groupB], 1); throw new Exception("Capacity bypass"); }
catch (WorkspaceException ex) when (ex.Status == 409) { Check(true, "F04 final group capacity enforced"); }
groupB.Location = "Different room";
try { DemoSchedulePolicy.Validate(groupA, [groupB], 2); throw new Exception("Conflict bypass"); }
catch (WorkspaceException ex) when (ex.Status == 409) { Check(true, "F04 different overlapping session rejected"); }
using var templateDefinition = JsonDocument.Parse("""{"components":[{"type":"BODY","text":"Hi {{1}}, {{2}} at {{3}}. Due {{4}}."},{"type":"BUTTONS","buttons":[{"type":"URL","url":"https://rzp.io/i/{{1}}"}]}]}""");
var bound = TemplateComponents.Render(templateDefinition.RootElement, new(["Student","Course","DemoTime","Amount"],"PaymentUrl",""), new Dictionary<string,string> { ["Student"]="Student A",["Course"]="Course A",["DemoTime"]="15 Dec, 10 AM IST",["Amount"]="INR 1000.00",["PaymentUrl"]="https://rzp.io/i/correct-admission" });
Check(bound.Body.Contains("Student A, Course A") && bound.Body.Contains("INR 1000.00") && bound.ComponentsJson.Contains("correct-admission"), "F08 approved body/button snapshot preserves exact mapped domain values");
try { TemplateComponents.Render(templateDefinition.RootElement, new(["Student"],"PaymentUrl",""), new Dictionary<string,string>{{"Student","Student B"}}); throw new Exception("Incomplete mapping accepted"); }
catch (WorkspaceException) { Check(true,"F08 missing component mappings blocked"); }
try { TemplateComponents.Render(templateDefinition.RootElement, new(["Student","Course","DemoTime","Amount"],"PaymentUrl",""), new Dictionary<string,string>{{"Student","A"},{"Course","B"},{"DemoTime","C"},{"Amount","INR 1.00"},{"PaymentUrl","https://foreign.example/pay"}}); throw new Exception("Foreign prefix accepted"); }
catch (WorkspaceException) { Check(true,"F08 mismatched URL prefix blocked"); }
db.ChangeTracker.Clear();
account = await db.FeeAccounts.SingleAsync();
var feeRule = new AutomationRule { CompanyId = company.Id, Flow = "FeeDue", Template = "fee", Language = "en", Purpose = "Utility", FeeTarget = "Balance", BodyBindingsJson = "[\"Student\",\"Course\",\"Amount\"]", UrlBinding = "PaymentUrl" };
var feeRun = new AutomationRun { CompanyId = company.Id, LeadId = lead.Id, SourceId = account.Id, SourceVersion = account.Version };
waAccount.TemplatesJson = """[{"name":"fee","language":"en","category":"UTILITY","status":"APPROVED","components":[{"type":"BODY","text":"{{1}} / {{2}}: {{3}}"},{"type":"BUTTONS","buttons":[{"type":"URL","url":"https://rzp.io/i/{{1}}"}]}]}]""";
db.Add(new FeeLink { CompanyId = company.Id, FeeAccountId = account.Id, RequestKey = Guid.NewGuid(), Mode = "test", AmountPaise = account.AgreedPaise, State = "Ready", ProviderId = "plink_test", Url = "https://rzp.io/i/test-only" });
db.Add(new FeeLink { CompanyId = company.Id, FeeAccountId = account.Id, RequestKey = Guid.NewGuid(), Mode = "live", AmountPaise = account.AgreedPaise - 200000, State = "Ready", ProviderId = "plink_live", Url = "https://rzp.io/i/live-only" });
await db.SaveChangesAsync();
waAccount.TestMode = true;
var testRendered = await new FollowUpApi.Features.Automations.AutomationContent(db).Render(feeRule, feeRun, waAccount, default);
Check(testRendered.Body.Contains("INR 20000.00") && testRendered.ComponentsJson.Contains("test-only"), "F08 test automation ignores manual real receipts and selects only test link");
waAccount.TestMode = false;
var liveRendered = await new FollowUpApi.Features.Automations.AutomationContent(db).Render(feeRule, feeRun, waAccount, default);
Check(liveRendered.Body.Contains("INR 18000.00") && liveRendered.ComponentsJson.Contains("live-only") && !liveRendered.ComponentsJson.Contains("test-only"), "F08 real automation binds manual-adjusted outstanding and matching live link");
var person = new Applicant { CompanyId = company.Id, Name = "Collection QA" };
db.Add(person);
var fresh = new Lead { CompanyId = company.Id, ApplicantId = person.Id, CourseId = course.Id, LeadName = person.Name };
db.Add(fresh);
await db.SaveChangesAsync();
await db.Entry(fresh).ReloadAsync();
var setup = new ManualFee(Guid.NewGuid(), 0, "Collect", 0, null, "", "", "", DateTimeOffset.UtcNow,
    new CollectionPlan(person.Id, intake.Id, 2000000, 0, fresh.CreatedOn, DateTimeOffset.UtcNow.AddDays(7)));
async Task CollectTest(ManualFee request, string expected)
{
    await using var scope = new AppDbContext(options);
    var recovery = Recovery(scope);
    var op = (PendingOperation)await recovery.Prepare(company.Id, user.Id, "manual", fresh.Id, JsonSerializer.SerializeToElement(request, json), default);
    var result = (PendingOperation)await recovery.Resolve(company.Id, user.Id, op.Id, false, default);
    Check(result.State == expected, "Collect Fees " + expected + " " + result.Result);
    await recovery.Resolve(company.Id, user.Id, op.Id, true, default);
}
var token = setup with { RequestKey = Guid.NewGuid(), AmountPaise = 100000, Method = "Cash", Reference = "QA1", Reason = "Deposit" };
await CollectTest(token with { AmountPaise = 3000000 }, "Rejected");
Check(!await db.Admissions.AnyAsync(x => x.LeadId == fresh.Id) && !await db.FeeAccounts.AnyAsync(x => x.LeadId == fresh.Id), "Excess receipt rolls back pending admission and plan");
await CollectTest(setup, "Confirmed");
await CollectTest(setup, "Confirmed");
var ledger = await db.FeeAccounts.AsNoTracking().SingleAsync(x => x.LeadId == fresh.Id);
Check(ledger.AgreedPaise == 2000000 && ledger.DueAt != null && !await db.FeeEntries.AnyAsync(x => x.FeeAccountId == ledger.Id), "Unpaid plan has no receipt");
await db.Entry(fresh).ReloadAsync();
token = token with { Version = ledger.Version, Collection = setup.Collection! with { ExpectedUpdatedOn = fresh.UpdatedOn!.Value, AdmissionVersion = 1 } };
await CollectTest(token, "Confirmed");
await CollectTest(token, "Confirmed");
await CollectTest(token with { RequestKey = Guid.NewGuid() }, "Rejected");
async Task<JsonElement> Balances(string state) => JsonSerializer.SerializeToElement(
    await Finance(db).Workspace(company.Id, user.Id, person.Name, state, 1, default), json).GetProperty("items");
Check((await Balances("outstanding"))[0].GetProperty("outstanding").GetInt64() == 1900000, "Payments > Outstanding lists the remaining INR 19000");
var receipts = await db.FeeEntries.Where(x => x.FeeAccountId == ledger.Id).ToListAsync();
Check(receipts.Count == 1 && FinanceManager.Totals(ledger, receipts).Outstanding == 1900000, "One receipt and INR 19000 outstanding after replay");
await CollectTest(token with { RequestKey = Guid.NewGuid(), Version = ledger.Version + 1, AmountPaise = 1900000, Reference = "QA2" }, "Confirmed");
Check((await db.FeeAccounts.AsNoTracking().SingleAsync(x => x.Id == ledger.Id)).DueAt == null, "Settlement clears due date");
Check((await Balances("outstanding")).GetArrayLength() == 0 && (await Balances("settled")).GetArrayLength() == 1, "Settled student leaves Outstanding");
Console.WriteLine($"PASS {count} repair checks");

sealed class NoNetworkCloud : IWhatsAppCloud {
    public Task<string> Send(WhatsAppAccount a, string recipient, WhatsAppMessage m, CancellationToken ct) => throw new Exception("No real sends in repairs");
    public Task<string> Sync(WhatsAppAccount a, CancellationToken ct) => Task.FromResult("[]");
}

sealed class QaEnvironment : Microsoft.AspNetCore.Hosting.IWebHostEnvironment {
    public string ApplicationName { get; set; } = "Repairs";
    public string EnvironmentName { get; set; } = "Development";
    public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
    public string WebRootPath { get; set; } = Directory.GetCurrentDirectory();
    public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
}
