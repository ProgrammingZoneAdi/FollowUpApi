using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.WhatsApp;
using FollowUpApi.Features.Automations;
using FollowUpApi.Features.Reporting;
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
connection.Database = "postgres"; var name = "followup_feature13_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using (var pg = new NpgsqlConnection(connection.ConnectionString)) { await pg.OpenAsync(); await using var cmd = new NpgsqlCommand("CREATE DATABASE \"" + name + "\"", pg); await cmd.ExecuteNonQueryAsync(); }
connection.Database = name; Console.WriteLine("Retained isolated database: " + name);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
await using var db = new AppDbContext(options); await db.Database.MigrateAsync(); await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Additive migration and repeated migration");

var tenant = new Company { CompanyName = "Outcome reporting QA" }; var other = new Company { CompanyName = "Other institute" };
var owner = new AppUser { Name = "QA owner", Email = "report-owner@example.invalid", Mobile = "9996000001" };
var staff = new AppUser { Name = "Counsellor first", Email = "report-staff@example.invalid", Mobile = "9996000002" };
var second = new AppUser { Name = "Counsellor reassigned", Email = "report-next@example.invalid", Mobile = "9996000003" };
var course = new Course { CompanyId = tenant.Id, CourseName = "Advanced coaching programme with a deliberately long name" };
var source = new LeadSource { CompanyId = tenant.Id, SourceName = "Website" };
var source2 = new LeadSource { CompanyId = tenant.Id, SourceName = "Referral" };
var intake = new CourseIntake { CompanyId = tenant.Id, CourseId = course.Id, Name = "Winter intake", StartsOn = DateOnly.FromDateTime(DateTime.UtcNow) };
var applicant = new Applicant { CompanyId = tenant.Id, Name = "QA applicant" };
db.AddRange(tenant, other, owner, staff, second, course, source, source2, intake, applicant,
    new LinkCompanyUser { CompanyId = tenant.Id, UserId = owner.Id, Role = "Owner" },
    new LinkCompanyUser { CompanyId = tenant.Id, UserId = staff.Id, Role = "Counsellor" },
    new LinkCompanyUser { CompanyId = tenant.Id, UserId = second.Id, Role = "Counsellor" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var now = DateTime.UtcNow;
Lead Lead(string name, DateTime created, string status = "New") => new() { CompanyId = tenant.Id, ApplicantId = applicant.Id, LeadName = name, CreatedOn = created, CourseId = course.Id, IntakeId = intake.Id, SourceId = source.Id, AssignedToUserId = staff.Id, Status = status, CreatedBy = owner.Id };
var won = Lead("Legacy Won—not an admission", now.AddMinutes(-30), "Won");
var admitted = Lead("Confirmed student", now.AddMinutes(-30), "Won");
var open = Lead("=SUM(1,2)", now.AddMinutes(-30)); open.NextFollowUpDate = now.AddDays(-3);
var older = Lead("Earlier cohort / current period payment", now.AddDays(-10));
db.AddRange(won, admitted, open, older); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var admission = new Admission { CompanyId = tenant.Id, LeadId = admitted.Id, ApplicantId = applicant.Id, CourseId = course.Id, IntakeId = intake.Id, State = "Confirmed", ConfirmedOn = now.AddMinutes(-10), ConfirmedBy = owner.Id, AgreedFeePaise = 2000000 };
var oldAdmission = new Admission { CompanyId = tenant.Id, LeadId = older.Id, ApplicantId = applicant.Id, CourseId = course.Id, IntakeId = intake.Id, State = "Confirmed", ConfirmedOn = now.AddMinutes(-10), ConfirmedBy = owner.Id, AgreedFeePaise = 2000000 };
var fee = new FeeAccount { CompanyId = tenant.Id, LeadId = older.Id, AdmissionId = oldAdmission.Id, AgreedPaise = 2000000, DepositPaise = 100000 };
var attended = new DemoBooking { CompanyId = tenant.Id, LeadId = admitted.Id, CourseId = course.Id, IntakeId = intake.Id, CounsellorId = staff.Id, Outcome = "Attended", StartsAt = now.AddHours(-2), EndsAt = now.AddHours(-1), UpdatedOn = now.AddMinutes(-20), CreatedOn = now.AddHours(-2) };
var cancelled = new DemoBooking { CompanyId = tenant.Id, LeadId = open.Id, CourseId = course.Id, IntakeId = intake.Id, CounsellorId = staff.Id, Outcome = "Cancelled", StartsAt = now.AddHours(-2), EndsAt = now.AddHours(-1), CreatedOn = now.AddHours(-2) };
db.AddRange(admission, oldAdmission, fee, attended, cancelled,
    new LeadFollowUp { CompanyId = tenant.Id, LeadId = admitted.Id, FollowUpType = "Call", Outcome = "No answer", FollowUpDate = now.AddMinutes(-25), CreatedBy = staff.Id },
    new LeadFollowUp { CompanyId = tenant.Id, LeadId = admitted.Id, FollowUpType = "Call", Outcome = "Connected", FollowUpDate = now.AddMinutes(-20), CreatedBy = staff.Id });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var receipt = new FeeEntry { CompanyId = tenant.Id, FeeAccountId = fee.Id, Kind = "Receipt", AmountPaise = 100000, Evidence = "Manual", Method = "Cash", OccurredAt = now.AddMinutes(-5), UniqueKey = "partial-one" };
db.AddRange(receipt,
    new FeeEntry { CompanyId = tenant.Id, FeeAccountId = fee.Id, Kind = "Receipt", AmountPaise = 200000, Evidence = "Manual", Method = "Bank", OccurredAt = now.AddMinutes(-4), UniqueKey = "partial-two" },
    new FeeEntry { CompanyId = tenant.Id, FeeAccountId = fee.Id, Kind = "Receipt", AmountPaise = 1000000, Evidence = "Razorpay test", Mode = "test", Merchant = "acc_qa", OccurredAt = now.AddMinutes(-3), UniqueKey = "sandbox-excluded" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
db.Add(new FeeEntry { CompanyId = tenant.Id, FeeAccountId = fee.Id, ReceiptId = receipt.Id, Kind = "Refund", AmountPaise = 50000, Evidence = "Manual", OccurredAt = now.AddMinutes(-2), UniqueKey = "refund-one" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
// Deliberately remove only fixture attribution to represent an unbackfilled legacy record.
await db.ReportingAttributions.Where(x => x.EntityId == won.Id).ExecuteDeleteAsync();
var service = new OutcomeReports(db, new CompanyAccessService(db), config);
var local = FollowUpApi.Common.InstituteTime.Window(tenant.Id, config, now).LocalDate;
var filter = new ReportFilter(DateOnly.FromDateTime(local).AddDays(-1), DateOnly.FromDateTime(local));
var report = await service.Build(tenant.Id, owner.Id, filter, default);
long Value(string metric) => report.Rows.Where(x => x.Metric == metric).Sum(x => x.AmountPaise);
Check(report.CohortCount == 3 && report.ConvertedCount == 1, "Cohort denominator excludes old enquiries; Won alone is not admission");
Check(report.Rows.Count(x => x.Metric == "admitted") == 2, "Period admissions separate from cohort conversion");
Check(Value("collections") == 300000 && Value("refunds") == 50000 && Value("net") == 250000, "Partial receipts and refund reconcile; sandbox excluded");
Check(Value("outstanding") == 1750000, "Outstanding derives from commitments and net ledger, not catalogue or Won");
Check(report.Rows.Count(x => x.Metric == "booked") == 2 && report.Rows.Count(x => x.Metric == "attended") == 1, "Cancelled booking is not attendance");
Check(report.Rows.Count(x => x.Metric == "attempted") == 2 && report.Rows.Count(x => x.Metric == "connected") == 1, "Attempted and explicit connected calls distinct");
Check(report.ResponseSample == 1 && report.FirstHumanMinutes == 5, "First manual attempt timing has explicit sample; missing data not zero");
Check(report.Rows.Count(x => x.Metric == "overdue") == 1, "Older overdue excludes today's calendar-day tasks");
Check(report.Rows.Single(x => x.Metric == "legacy-won").AttributionKnown == false, "Legacy attribution remains unknown");
foreach (var definition in OutcomeReports.Definitions)
{
    var view = JsonSerializer.SerializeToElement(await service.View(tenant.Id, owner.Id, filter, definition.Key, 1, default));
    var metric = view.GetProperty("metrics").EnumerateArray().Single(x => x.GetProperty("Key").GetString() == definition.Key);
    var rows = view.GetProperty("rows").EnumerateArray().ToArray();
    Check(metric.GetProperty("count").GetInt32() == rows.Length && view.GetProperty("total").GetInt32() == rows.Length
        && metric.GetProperty("value").GetInt64() == (definition.Money ? rows.Sum(x => x.GetProperty("AmountPaise").GetInt64()) : rows.Length), "Card/drill-down reconciliation: " + definition.Key);
}
var changing = await db.Leads.SingleAsync(x => x.Id == admitted.Id); changing.AssignedToUserId = second.Id; changing.SourceId = source2.Id;
var oldChanging = await db.Leads.SingleAsync(x => x.Id == older.Id); oldChanging.AssignedToUserId = second.Id; oldChanging.SourceId = source2.Id;
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
report = await service.Build(tenant.Id, owner.Id, filter with { CounsellorId = staff.Id, SourceId = source.Id }, default);
Check(report.Rows.Count(x => x.Metric == "cohort-admitted") == 1 && Value("collections") == 300000, "Reassignment/source edit preserve historical admission and ledger attribution");
report = await service.Build(tenant.Id, owner.Id, filter with { CounsellorId = second.Id }, default);
Check(!report.Rows.Any(x => x.Metric is "admitted" or "collections" or "cohort"), "New counsellor cannot inherit old event credit");
report = await service.Build(tenant.Id, owner.Id, filter with { SourceState = "unknown" }, default);
Check(report.CohortCount == 1 && report.Rows.Any(x => x.Metric == "legacy-won"), "Unknown-attribution bucket reconciles to legacy records");
report = await service.Build(tenant.Id, owner.Id, filter with { CourseId = Guid.NewGuid() }, default);
Check(report.Rows.Count == 0, "Foreign/nonexistent filter never leaks records");
async Task Denied(Func<Task> action, string label) { try { await action(); throw new Exception(label); } catch (WorkspaceException ex) when (ex.Status == 403) { Check(true, label); } }
await Denied(async () => { await service.Build(tenant.Id, staff.Id, filter, default); }, "Counsellor cannot read owner outcomes");
await Denied(async () => { await service.Build(other.Id, owner.Id, filter, default); }, "Tenant B cannot be accessed by tenant A owner");
await Denied(async () => { await service.Export(tenant.Id, staff.Id, filter, "cohort", default); }, "Unauthorized export rejected");
var csv = await service.Export(tenant.Id, owner.Id, filter, "cohort", default);
Check(csv.Contains("'=SUM(1,2)") && await db.DataExportAudits.AnyAsync(x => x.Kind == "OutcomeReport" && x.RecordCount == 3), "Export protects formulas and records matching scope/count audit");
await db.ReportingAttributions.Where(x => x.EntityId == attended.Id && x.Kind == "DemoAttended").ExecuteDeleteAsync();
report = await service.Build(tenant.Id, owner.Id, filter, default);
Check(!report.Rows.Any(x => x.Metric == "attended") && report.Rows.Count(x => x.Metric == "unknown-attendance") == 1, "Legacy attendance gets no invented timestamp");
var countBefore = await db.ReportingAttributions.CountAsync(); await db.SaveChangesAsync();
Check(await db.ReportingAttributions.CountAsync() == countBefore, "Unchanged SaveChanges does not duplicate snapshots");
var currentView = JsonSerializer.SerializeToElement(await service.View(tenant.Id, owner.Id, filter, "cohort", 1, default));
Check(currentView.GetProperty("costPerAdmission").ValueKind == JsonValueKind.Null, "Missing spend exposes unavailable cost metric");
var rolledBack = Lead("Rolled back enquiry", now);
await using (var transaction = await db.Database.BeginTransactionAsync())
{
    db.Add(rolledBack); await db.SaveChangesAsync(); await transaction.RollbackAsync();
}
db.ChangeTracker.Clear();
Check(!await db.Leads.AnyAsync(x => x.Id == rolledBack.Id) && !await db.ReportingAttributions.AnyAsync(x => x.LeadId == rolledBack.Id), "Attribution and business write roll back atomically");
await db.FeeEntries.Where(x => x.Kind == "Receipt" && x.Evidence == "Manual").ExecuteUpdateAsync(s => s.SetProperty(x => x.OccurredAt, now.AddDays(-10)));
report = await service.Build(tenant.Id, owner.Id, filter, default);
Check(Value("collections") == 0 && Value("refunds") == 50000 && Value("net") == -50000 && Value("outstanding") == 1750000, "Refund-period net may be negative without changing all-time outstanding");
await db.Leads.Where(x => x.Id == older.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.IsDeleted, true));
report = await service.Build(tenant.Id, owner.Id, filter, default);
Check(Value("refunds") == 50000 && Value("outstanding") == 1750000, "Deleted enquiry does not erase financial history or owed balance");
var boundary = DateTime.SpecifyKind(local.AddDays(-1).AddMinutes(-330), DateTimeKind.Utc);
var exactStart = Lead("IST exact start", boundary); var beforeStart = Lead("IST just before start", boundary.AddTicks(-10));
db.AddRange(exactStart, beforeStart); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
report = await service.Build(tenant.Id, owner.Id, filter, default);
Check(report.Rows.Any(x => x.Metric == "cohort" && x.Id == exactStart.Id) && !report.Rows.Any(x => x.Metric == "cohort" && x.Id == beforeStart.Id), "IST start inclusive and preceding instant excluded");
for (var i = 0; i < 55; i++) db.Add(Lead("Pagination fixture " + i, now.AddMinutes(-1)));
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var firstPage = JsonSerializer.SerializeToElement(await service.View(tenant.Id, owner.Id, filter, "cohort", 1, default));
var nextPage = JsonSerializer.SerializeToElement(await service.View(tenant.Id, owner.Id, filter, "cohort", 2, default));
var ids = firstPage.GetProperty("rows").EnumerateArray().Concat(nextPage.GetProperty("rows").EnumerateArray()).Select(x => x.GetProperty("Id").GetGuid()).ToArray();
Check(firstPage.GetProperty("rows").GetArrayLength() == 50 && ids.Length == firstPage.GetProperty("total").GetInt32() && ids.Distinct().Count() == ids.Length, "Paginated drill-down reconciles full total without duplicates");
Console.WriteLine($"Feature13: {count} checks passed. Isolated local database only; no provider calls.");
if (args.Contains("--serve"))
{
    config["urls"] = "http://127.0.0.1:55451";
    var b = WebApplication.CreateBuilder(); b.WebHost.UseUrls("http://127.0.0.1:55451"); b.Logging.ClearProviders();
    b.Services.AddSingleton<IConfiguration>(config); b.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection.ConnectionString));
    b.Services.AddScoped<ICompanyAccessService, CompanyAccessService>(); b.Services.AddScoped<OutcomeReports>();
    
    b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions, QaAuth>("QA", _ => { }); b.Services.AddAuthorization();
    await using var app = b.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapReportingEndpoints();
    app.MapGet("/assets/js/runtime-config.js", (HttpRequest req) => Results.Text("window.FollowUpRuntime=" + JsonSerializer.Serialize(new { environment = "development", apiBaseUrl = "http://" + req.Host }) + ";", "application/javascript"));
    var session = JsonSerializer.Serialize(new { access_token = owner.Id.ToString(), expires_on = DateTime.UtcNow.AddHours(2), user = new { user_id = owner.Id, name = "Isolated QA owner", company = "Isolated reporting QA" }, companies = new[] { new { company_id = tenant.Id, company_name = "Isolated WhatsApp QA", role = "Owner" } }, active_company_id = tenant.Id });
    var scripts = new[] { "vendor/jquery/jquery.min.js", "assets/js/runtime-config.js", "assets/js/config.js", "assets/js/core/html.js", "assets/js/core/storage.js", "assets/js/core/api-client.js", "assets/js/core/router.js", "assets/js/components/toast.js", "assets/js/components/ui.js", "assets/js/components/app-shell.js", "assets/js/features/dashboard/outcomes.js" };
    app.MapGet("/qa", () => Results.Content("<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>Outcome reporting isolated QA</title><link rel='stylesheet' href='/assets/css/tokens.css'><link rel='stylesheet' href='/assets/css/app.css'></head><body><div id='app'></div><div id='toast-root'></div><script>sessionStorage.setItem('followup.auth.session'," + JsonSerializer.Serialize(session) + ");</script>" + string.Concat(scripts.Select(s => "<script src='/" + s + "'></script>")) + "<script>FollowUp.router.register('/dashboard',{render:FollowUp.outcomeReports.render});FollowUp.router.start();</script></body></html>", "text/html", Encoding.UTF8));
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www")) });
    await app.StartAsync(); Console.WriteLine("Isolated UI: http://127.0.0.1:55451/qa#/dashboard"); await app.WaitForShutdownAsync();
}

sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ", ""), out var id)) return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "QA")), "QA")));
    }
}




