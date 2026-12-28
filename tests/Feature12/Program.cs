using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.WhatsApp;
using FollowUpApi.Features.Automations;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FollowUpApi.Domain.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

int count = 0;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); count++; }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").Build();
var connection = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (connection.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only isolated local PostgreSQL is allowed");
connection.Database = "postgres"; var name = "followup_feature12_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using (var pg = new NpgsqlConnection(connection.ConnectionString)) { await pg.OpenAsync(); await using var cmd = new NpgsqlCommand("CREATE DATABASE \"" + name + "\"", pg); await cmd.ExecuteNonQueryAsync(); }
connection.Database = name; Console.WriteLine("Retained isolated database: " + name);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
await using var db = new AppDbContext(options); await db.Database.MigrateAsync(); await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Additive migration and repeated migration");
var secrets = new CloudSecrets(new EphemeralDataProtectionProvider()); var provider = new TestCloud();
WhatsAppManager Manager(AppDbContext d) => new(d, new CompanyAccessService(d), config, secrets, provider);
WhatsAppProcessor Processor(AppDbContext d) => new(d, Manager(d), secrets, provider);
async Task Denied(Func<Task> act, int code, string label) { try { await act(); throw new Exception(label); } catch (WorkspaceException ex) when (ex.Status == code) { Check(true, label); } finally { db.ChangeTracker.Clear(); } }
var tenant = new Company { CompanyName = "WhatsApp isolated QA" }; var other = new Company { CompanyName = "Other institute" };
var owner = new AppUser { Name = "QA Owner", Email = "wa-owner@example.invalid", Mobile = "9993000001" };
var staff = new AppUser { Name = "Counsellor One", Email = "wa-one@example.invalid", Mobile = "9993000002" };
var staff2 = new AppUser { Name = "Counsellor Two", Email = "wa-two@example.invalid", Mobile = "9993000003" };
var one = new Applicant { CompanyId = tenant.Id, Name = "Sibling One" }; var two = new Applicant { CompanyId = tenant.Id, Name = "Sibling Two" };
const string phone = "919993000010";
var contact = new ContactPoint { CompanyId = tenant.Id, RawValue = "+" + phone, CanonicalValue = "+" + phone };
var lead1 = new Lead { CompanyId = tenant.Id, ApplicantId = one.Id, ContactPointId = contact.Id, LeadName = one.Name, AssignedToUserId = staff.Id };
var lead2 = new Lead { CompanyId = tenant.Id, ApplicantId = two.Id, ContactPointId = contact.Id, LeadName = two.Name, AssignedToUserId = staff2.Id };
db.AddRange(tenant, other, owner, staff, staff2, one, two, contact, lead1, lead2,
    new ApplicantContact { CompanyId = tenant.Id, ApplicantId = one.Id, ContactPointId = contact.Id, Relationship = "Guardian" },
    new ApplicantContact { CompanyId = tenant.Id, ApplicantId = two.Id, ContactPointId = contact.Id, Relationship = "Guardian" },
    new LinkCompanyUser { CompanyId = tenant.Id, UserId = owner.Id, Role = "Owner" }, new LinkCompanyUser { CompanyId = tenant.Id, UserId = staff.Id, Role = "Counsellor" }, new LinkCompanyUser { CompanyId = tenant.Id, UserId = staff2.Id, Role = "Counsellor" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var setup = new AccountSetup(0, "1234567890", "2234567890", "v23.0", "EXPLICIT_LOCAL_TEST_TOKEN", "EXPLICIT_LOCAL_APP_SECRET", "EXPLICIT_LOCAL_VERIFY_TOKEN", true, true, phone, 25);

await Manager(db).Setup(tenant.Id, owner.Id, setup, default);
await Manager(db).Sync(tenant.Id, owner.Id, default); db.ChangeTracker.Clear();
AutomationManager Auto(AppDbContext d) => new(d, Manager(d));
var conversation = new WhatsAppConversation { CompanyId = tenant.Id, Recipient = phone };
db.Add(conversation); db.Add(new WhatsAppConsent { CompanyId = tenant.Id, ConversationId = conversation.Id, Purpose = "All", Granted = true, Source = "Explicit isolated QA", EvidenceAt = DateTime.UtcNow.AddHours(-2) });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var input = new RuleWrite(0, true, "admission_update", "en", "Utility", null, 0, 60, 0, 24, "Asia/Kolkata", 25, 10, "Deposit");
await Denied(async () => { await Auto(db).Save(tenant.Id, staff.Id, "Demo", input, default); }, 403, "Counsellor cannot activate automation");
await Denied(async () => { await Auto(db).List(other.Id, owner.Id, default); }, 403, "Cross-tenant automation denied");
await Denied(async () => { await Auto(db).Save(tenant.Id, owner.Id, "Demo", input with { Template = "unapproved" }, default); }, 409, "Unapproved template blocks activation");
var ack = (AutomationRule)await Auto(db).Save(tenant.Id, owner.Id, "Acknowledgement", input, default); db.ChangeTracker.Clear();
Check((await Auto(db).Candidates(ack, 1, false, default)).Count == 0, "Activation excludes historical enquiries");
await db.AutomationRules.Where(x => x.Id == ack.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.ActivatedAt, DateTime.UtcNow.AddMinutes(-10)));
ack = await db.AutomationRules.AsNoTracking().SingleAsync();
await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ => { await using var d = new AppDbContext(options); await Auto(d).Work(default); }));
Check(await db.AutomationRuns.CountAsync() == 2 && await db.WhatsAppMessages.CountAsync() == 2, "Concurrent duplicate reconciliation creates one action per enquiry");
await Auto(db).Work(default); db.ChangeTracker.Clear();
Check(await db.WhatsAppMessages.CountAsync() == 2, "Restart/replay does not duplicate outbox messages");
await db.WhatsAppConversations.Where(x => x.Id == conversation.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastInboundAt, DateTime.UtcNow));
await Processor(db).Work(default); db.ChangeTracker.Clear(); await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == 0 && await db.WhatsAppMessages.AllAsync(x => x.State == "Suppressed"), "Late shared-parent reply suppresses both queued sibling messages");
await db.WhatsAppConversations.ExecuteUpdateAsync(s => s.SetProperty(x => x.LastInboundAt, (DateTime?)null));
await db.AutomationRules.ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false));
var demoRule = (AutomationRule)await Auto(db).Save(tenant.Id, owner.Id, "Demo", input, default); db.ChangeTracker.Clear();
var course = new Course { CompanyId = tenant.Id, CourseName = "Very long coaching course name for mobile overflow verification", Status = "Active" };
var intake = new CourseIntake { CompanyId = tenant.Id, CourseId = course.Id, Name = "January intake", StartsOn = DateOnly.FromDateTime(DateTime.UtcNow) };
db.AddRange(course, intake); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await db.Leads.ExecuteUpdateAsync(s => s.SetProperty(x => x.CourseId, course.Id).SetProperty(x => x.IntakeId, intake.Id));
var demo = new DemoBooking { CompanyId = tenant.Id, LeadId = lead1.Id, CourseId = course.Id, IntakeId = intake.Id, CounsellorId = staff.Id, StartsAt = DateTime.UtcNow.AddMinutes(30), EndsAt = DateTime.UtcNow.AddMinutes(60), CreatedBy = owner.Id };
db.Add(demo); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await Auto(db).Work(default); db.ChangeTracker.Clear();
Check(await db.AutomationRuns.CountAsync(x => x.RuleId == demoRule.Id) == 2, "Booking creates confirmation and reminder phases");
await db.DemoBookings.Where(x => x.Id == demo.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Version, 2).SetProperty(x => x.StartsAt, DateTime.UtcNow.AddHours(3)));
await Processor(db).Work(default); db.ChangeTracker.Clear(); await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == 0 && await db.WhatsAppMessages.AllAsync(x => x.State == "Suppressed"), "Reschedule version invalidates queued old appointment messages");
await db.AutomationRules.ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false));
var noShow = (AutomationRule)await Auto(db).Save(tenant.Id, owner.Id, "NoShow", input, default); db.ChangeTracker.Clear();
await db.DemoBookings.Where(x => x.Id == demo.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Outcome, "No-show").SetProperty(x => x.UpdatedOn, DateTime.UtcNow).SetProperty(x => x.Version, 3));
await Auto(db).Work(default); db.ChangeTracker.Clear();
var recovery = await db.AutomationRuns.AsNoTracking().SingleAsync(x => x.RuleId == noShow.Id);
db.Add(new LeadFollowUp { CompanyId = tenant.Id, LeadId = lead1.Id, Remark = "Staff called student; stop automated recovery", CreatedBy = staff.Id });
await db.SaveChangesAsync(); db.ChangeTracker.Clear(); await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == 0 && (await db.WhatsAppMessages.SingleAsync(x => x.AutomationRunId == recovery.Id)).State == "Suppressed", "Human outcome after scheduling pauses no-show sequence");
db.ChangeTracker.Clear();
await db.AutomationRules.ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false));
var feeRule = (AutomationRule)await Auto(db).Save(tenant.Id, owner.Id, "FeeDue", input, default); db.ChangeTracker.Clear();
var admission = new Admission { CompanyId = tenant.Id, LeadId = lead2.Id, ApplicantId = two.Id, CourseId = course.Id, IntakeId = intake.Id, AgreedFeePaise = 2000000 };
var fee = new FeeAccount { CompanyId = tenant.Id, LeadId = lead2.Id, AdmissionId = admission.Id, AgreedPaise = 2000000, DepositPaise = 100000, DueAt = DateTime.UtcNow };
db.AddRange(admission, fee); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await db.Leads.Where(x => x.Id == lead2.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "Won"));
await Auto(db).Work(default); db.ChangeTracker.Clear();
var feeRun = await db.AutomationRuns.AsNoTracking().SingleAsync(x => x.RuleId == feeRule.Id);
Check(feeRun.State == "Queued", "Sales Won does not stop legitimate unpaid token task");
db.Add(new FeeEntry { CompanyId = tenant.Id, FeeAccountId = fee.Id, Kind = "Receipt", AmountPaise = 100000, Evidence = "Razorpay test", Mode = "test", Merchant = "acc_qa", UniqueKey = "test-only", OccurredAt = DateTime.UtcNow });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
Check((await Auto(db).Eligibility(feeRule, feeRun, default)).Reason == "", "Sandbox receipt is not real paid deposit");
db.Add(new FeeEntry { CompanyId = tenant.Id, FeeAccountId = fee.Id, Kind = "Receipt", AmountPaise = 100000, Evidence = "Manual", UniqueKey = "real-manual", OccurredAt = DateTime.UtcNow });
await db.SaveChangesAsync(); db.ChangeTracker.Clear(); await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == 0 && (await db.WhatsAppMessages.SingleAsync(x => x.AutomationRunId == feeRun.Id)).State == "Suppressed", "Verified token payment before dispatch stops token reminder");
db.ChangeTracker.Clear();
var quiet = new AutomationRule { StartHour = 9, EndHour = 19, TimeZone = "Asia/Kolkata" };
Check(AutomationManager.AllowedAt(new DateTime(2026, 12, 8, 18, 31, 0, DateTimeKind.Utc), quiet) == new DateTime(2026, 12, 9, 3, 30, 0, DateTimeKind.Utc), "IST midnight quiet hours defer until next working day");
Check(AutomationManager.AllowedAt(new DateTime(2026, 12, 8, 3, 30, 0, DateTimeKind.Utc), quiet) == new DateTime(2026, 12, 8, 3, 30, 0, DateTimeKind.Utc), "Working-hour inclusive start boundary");
await Denied(async () => { await Auto(db).Save(tenant.Id, owner.Id, "FeeDue", input, default); }, 409, "Stale configuration rejected");
await db.AutomationRules.ExecuteUpdateAsync(s => s.SetProperty(x => x.Enabled, false));
await db.Leads.Where(x => x.Id == lead2.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "New"));
ack = await db.AutomationRules.AsNoTracking().SingleAsync(x => x.Flow == "Acknowledgement");
var tests = new TestRun(Guid.NewGuid(), lead2.Id, lead2.Id, 1, "Acknowledgement");
var test = (AutomationRun)await Auto(db).Test(tenant.Id, owner.Id, "Acknowledgement", tests, default); db.ChangeTracker.Clear();
await Auto(db).Test(tenant.Id, owner.Id, "Acknowledgement", tests, default); db.ChangeTracker.Clear();
Check(await db.AutomationRuns.CountAsync(x => x.TestRequestId == tests.RequestKey) == 1, "Selected test retry remains one run");
await Auto(db).Work(default); db.ChangeTracker.Clear();
await db.WhatsAppConversations.ExecuteUpdateAsync(s => s.SetProperty(x => x.BroadOptOut, true));
await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == 0 && (await db.WhatsAppMessages.SingleAsync(x => x.AutomationRunId == test.Id)).State == "Suppressed", "Late opt-out prevents selected test sending");
db.ChangeTracker.Clear();
await db.WhatsAppConversations.ExecuteUpdateAsync(s => s.SetProperty(x => x.BroadOptOut, false));
var success = (AutomationRun)await Auto(db).Test(tenant.Id, owner.Id, "Acknowledgement", tests with { RequestKey = Guid.NewGuid() }, default); db.ChangeTracker.Clear();
await Auto(db).Work(default); db.ChangeTracker.Clear();
await Task.WhenAll(Enumerable.Range(0,2).Select(async _ => { await using var d = new AppDbContext(options); await Processor(d).Work(default); }));
Check(provider.Sends == 1 && (await db.WhatsAppMessages.SingleAsync(x => x.AutomationRunId == success.Id)).State == "Accepted", "Concurrent workers deliver selected local test once, accepted not delivered");
Check(await db.WhatsAppMessages.Where(x => x.AutomationRunId != null).AllAsync(x => x.LeadId == null), "Automated shared-contact messages stay in manager triage");
db.ChangeTracker.Clear();
var cap = await Auto(db).CapReason(new AutomationRule { CompanyId = tenant.Id, Id = ack.Id, TimeZone = "Asia/Kolkata", DailyCap = 25, RecipientCap = 1 }, new AutomationRun(), conversation.Id, default);
Check(cap.Contains("frequency"), "Recipient frequency cap applies across sibling enquiries");
var preview = JsonSerializer.SerializeToElement(await Auto(db).Preview(tenant.Id, owner.Id, "Acknowledgement", 1, default));
Check(preview.GetProperty("rows").GetArrayLength() == 2 && preview.GetProperty("rows").EnumerateArray().All(x => !x.GetProperty("eligible").GetBoolean()), "Dry run reconciles exact already-processed recipient exclusions");
Console.WriteLine($"Feature12: {count} checks passed. Explicit LOCAL TEST TRANSPORT; no Meta calls or real recipients.");
if (args.Contains("--serve"))
{
    config["urls"] = "http://127.0.0.1:55450";
    var b = WebApplication.CreateBuilder(); b.WebHost.UseUrls("http://127.0.0.1:55450"); b.Logging.ClearProviders();
    b.Services.AddSingleton<IConfiguration>(config); b.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection.ConnectionString));
    b.Services.AddScoped<ICompanyAccessService, CompanyAccessService>(); b.Services.AddSingleton(secrets); b.Services.AddSingleton<IWhatsAppCloud>(provider);
    b.Services.AddScoped<AutomationManager>(); b.Services.AddScoped<WhatsAppManager>(); b.Services.AddScoped<WhatsAppProcessor>();
    b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions, QaAuth>("QA", _ => { }); b.Services.AddAuthorization();
    await using var app = b.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapWhatsAppEndpoints(); app.MapAutomationEndpoints();
    app.MapGet("/assets/js/runtime-config.js", (HttpRequest req) => Results.Text("window.FollowUpRuntime=" + JsonSerializer.Serialize(new { environment = "development", apiBaseUrl = "http://" + req.Host }) + ";", "application/javascript"));
    var session = JsonSerializer.Serialize(new { access_token = owner.Id.ToString(), expires_on = DateTime.UtcNow.AddHours(2), user = new { user_id = owner.Id, name = "Isolated QA owner", company = "Local test transport — no real sends" }, companies = new[] { new { company_id = tenant.Id, company_name = "Isolated WhatsApp QA", role = "Owner" } }, active_company_id = tenant.Id });
    var scripts = new[] { "vendor/jquery/jquery.min.js", "assets/js/runtime-config.js", "assets/js/config.js", "assets/js/core/html.js", "assets/js/core/storage.js", "assets/js/core/api-client.js", "assets/js/core/router.js", "assets/js/components/toast.js", "assets/js/components/ui.js", "assets/js/components/app-shell.js", "assets/js/features/leads/whatsapp.js", "assets/js/features/leads/automations.js" };
    app.MapGet("/qa", () => Results.Content("<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>Automations isolated QA</title><link rel='stylesheet' href='/assets/css/tokens.css'><link rel='stylesheet' href='/assets/css/app.css'></head><body><div id='app'></div><div id='toast-root'></div><script>sessionStorage.setItem('followup.auth.session'," + JsonSerializer.Serialize(session) + ");</script>" + string.Concat(scripts.Select(s => "<script src='/" + s + "'></script>")) + "<script>FollowUp.router.register('/automations',{render:FollowUp.automations.render});FollowUp.router.start();</script></body></html>", "text/html", Encoding.UTF8));
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www")) });
    await app.StartAsync(); Console.WriteLine("Isolated UI: http://127.0.0.1:55450/qa#/automations"); await app.WaitForShutdownAsync();
}

sealed class TestCloud : IWhatsAppCloud
{
    public int Sends; public bool ThrowAfterAccept;
    public Task<string> Send(WhatsAppAccount a, string recipient, WhatsAppMessage m, CancellationToken ct)
    { Sends++; if (ThrowAfterAccept) throw new HttpRequestException("Simulated lost response after acceptance"); return Task.FromResult("wamid.QA_OUT" + Sends); }
    public Task<string> Sync(WhatsAppAccount a, CancellationToken ct) => Task.FromResult("[{\"name\":\"admission_update\",\"language\":\"en\",\"status\":\"APPROVED\",\"category\":\"UTILITY\",\"components\":[{\"type\":\"BODY\",\"text\":\"Please contact the institute about your enquiry.\"}]}]");
}

sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ", ""), out var id)) return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "QA")), "QA")));
    }
}


