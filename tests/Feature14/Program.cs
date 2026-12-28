using System.Text.Json;
using System.Security.Claims;
using System.Text;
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
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Institute;
using FollowUpApi.Features.CompanyManagement;
using FollowUpApi.Features.Leads;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

int count = 0;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); count++; }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").Build();
var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (cs.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only isolated local PostgreSQL allowed");
cs.Database = "postgres";
var name = "followup_feature14_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using (var pg = new NpgsqlConnection(cs.ConnectionString)) { await pg.OpenAsync(); await using var cmd = new NpgsqlCommand("CREATE DATABASE \"" + name + "\"", pg); await cmd.ExecuteNonQueryAsync(); }
cs.Database = name; Console.WriteLine("Retained isolated database: " + name);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db = new AppDbContext(options);
await db.Database.MigrateAsync(); await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Migration and repeated migration");
var access = new CompanyAccessService(db);
var onboard = await new CompanyManager(db, new PasswordHasher<AppUser>(), NullLogger<CompanyManager>.Instance, access).OnboardCompanyAsync(new CompanyOnboardRequest { CompanyName = "Setup QA", OwnerName = "QA Owner", Email = "setup@example.invalid", Mobile = "9998000001", Password = "Strong-QA-Password42!" });
Check(onboard.Success, "New institute through existing onboarding service: " + onboard.Message);
var tenant = onboard.Data!.CompanyId; var owner = onboard.Data.UserId;
var service = new InstituteManager(db, access, config);
JsonElement Json(object value) => JsonSerializer.SerializeToElement(value);
async Task Reject(Func<Task<object>> action, int status, string label)
{
    db.ChangeTracker.Clear();
    try { await action(); throw new Exception("Expected rejection: " + label); }
    catch (WorkspaceException ex) { Check(ex.Status == status, label); }
    finally { db.ChangeTracker.Clear(); }
}
var initial = Json(await service.Checklist(tenant, owner, default));
Check(initial.GetProperty("steps").EnumerateArray().Single(x => x.GetProperty("key").GetString() == "whatsapp").GetProperty("state").GetString() == "Optional", "Missing provider is optional, not fake success");
var version = initial.GetProperty("version").GetInt64();
await service.Save(tenant, owner, new(version, "Asia/Kolkata", true, null), default); db.ChangeTracker.Clear();
Check(Json(await service.Checklist(tenant, owner, default)).GetProperty("ImportNotNeeded").GetBoolean(), "Setup choice survives reload");
var created = await new LeadManager(db, access, NullLogger<LeadManager>.Instance, config).CreateLeadAsync(tenant, owner, new CreateLeadRequest { LeadName = "First real enquiry", Mobile = "9998000099", AssignedToUserId = owner, ApplicantDecision = "New", ContactRelationship = "Self" });
Check(created.Success, "First enquiry through compatible service: " + created.Message);
db.ChangeTracker.Clear();
var first = await db.Leads.SingleAsync(x => x.Id == created.Data!.LeadId);
await new WorkspaceManager(db, access, new FollowUpManager(db, access, NullLogger<FollowUpManager>.Instance, config), config).Record(tenant, owner, first.Id, new OutcomeRequest(Guid.NewGuid(), first.UpdatedOn ?? first.CreatedOn, "No answer", "Call", "Onboarding first action", DateTimeOffset.UtcNow.AddDays(1)), default);
db.ChangeTracker.Clear();
await service.Save(tenant, owner, new(version + 1, "Asia/Kolkata", true, first.Id), default); db.ChangeTracker.Clear();
Check(Json(await service.Checklist(tenant, owner, default)).GetProperty("steps").EnumerateArray().Single(x => x.GetProperty("key").GetString() == "test").GetProperty("state").GetString() == "Completed", "Real enquiry/action completes checklist without database edits");
version++;
await Reject(() => service.Save(tenant, owner, new(version, "UTC", false, null), default), 409, "Stale setup version rejected");
await Reject(() => service.Save(tenant, owner, new(version + 1, "invalid-zone", false, null), default), 400, "Invalid timezone rejected");
await Reject(() => service.Save(tenant, owner, new(version + 1, null!, false, null), default), 400, "Missing timezone rejected");
var other = new Company { CompanyName = "Other tenant" };
var staff = new AppUser { Name = "Leaving counsellor", Email = "leaving@example.invalid", Mobile = "9998000002" };
var next = new AppUser { Name = "Replacement", Email = "next@example.invalid", Mobile = "9998000003" };
db.AddRange(other, staff, next, new LinkCompanyUser { CompanyId = tenant, UserId = staff.Id, Role = "Counsellor" }, new LinkCompanyUser { CompanyId = tenant, UserId = next.Id, Role = "Counsellor" }, new LinkCompanyUser { CompanyId = other.Id, UserId = staff.Id, Role = "Owner" });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var lead = new Lead { CompanyId = tenant, LeadName = "Open enquiry", AssignedToUserId = staff.Id, NextFollowUpDate = DateTime.UtcNow.AddDays(1) };
var closed = new Lead { CompanyId = tenant, LeadName = "Closed financial context", AssignedToUserId = staff.Id, Status = "Won" };
var foreign = new Lead { CompanyId = other.Id, LeadName = "Private other tenant" };
db.AddRange(lead, closed, foreign); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var course = new Course { CompanyId = tenant, CourseName = "Demo course" };
var intake = new CourseIntake { CompanyId = tenant, CourseId = course.Id, Name = "Current intake", StartsOn = DateOnly.FromDateTime(DateTime.UtcNow) };
var demo = new DemoBooking { CompanyId = tenant, LeadId = lead.Id, CourseId = course.Id, IntakeId = intake.Id, CounsellorId = staff.Id, StartsAt = DateTime.UtcNow.AddDays(2), EndsAt = DateTime.UtcNow.AddDays(2).AddHours(1) };
var job = new ReminderJob { CompanyId = tenant, LeadId = lead.Id, SourceKind = "Sales", SourceId = lead.Id, RecipientId = staff.Id, DueAt = DateTime.UtcNow.AddDays(1), Purpose = "Due" };
var paymentJob = new ReminderJob { CompanyId = tenant, LeadId = closed.Id, SourceKind = "Payment", SourceId = Guid.NewGuid(), RecipientId = staff.Id, DueAt = DateTime.UtcNow.AddDays(1), Purpose = "Due" };
var thread = new WhatsAppConversation { CompanyId = tenant, OwnerId = staff.Id, Recipient = "+919998000002" };
var subscription = new BrowserPushSubscription { CompanyId = tenant, UserId = staff.Id, EndpointHash = "fixture-only" };
db.AddRange(course, intake, demo, job, paymentJob, thread, subscription); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await Reject(() => service.Save(tenant, owner, new(version + 1, "Asia/Kolkata", true, foreign.Id), default), 404, "Cross-tenant checkpoint rejected");
await Reject(() => service.Checklist(tenant, staff.Id, default), 403, "Counsellor cannot administer setup");
await Reject(() => service.Checklist(other.Id, owner, default), 403, "Cross-tenant setup denied");
await Reject(() => service.Preview(tenant, owner, owner, default), 409, "Self-deactivation blocked");
var preview = Json(await service.Preview(tenant, owner, staff.Id, default));
Check(preview.GetProperty("open").GetInt32() == 1 && preview.GetProperty("allAssigned").GetInt32() == 2, "Preview separates open and closed financial context");
var oldHash = preview.GetProperty("previewHash").GetString()!;
await Reject(() => service.Handover(tenant, owner, staff.Id, new(Guid.NewGuid(), oldHash, Guid.NewGuid()), default), 400, "Foreign replacement rejected");
var overlap = new DemoBooking { CompanyId = tenant, LeadId = lead.Id, CourseId = course.Id, IntakeId = intake.Id, CounsellorId = next.Id, StartsAt = demo.StartsAt, EndsAt = demo.EndsAt };
db.Add(overlap); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await Reject(() => service.Handover(tenant, owner, staff.Id, new(Guid.NewGuid(), oldHash, next.Id), default), 409, "Overlapping replacement demo blocks whole handover");
await db.DemoBookings.Where(x => x.Id == overlap.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.Outcome, "Cancelled"));
await db.Leads.Where(x => x.Id == lead.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedOn, DateTime.UtcNow));
await Reject(() => service.Handover(tenant, owner, staff.Id, new(Guid.NewGuid(), oldHash, next.Id), default), 409, "Changed work invalidates preview");
Check(await db.LinkCompanyUsers.AnyAsync(x => x.CompanyId == tenant && x.UserId == staff.Id && x.Status == "Active"), "Rejected handover leaves staff active");
await db.CourseIntakes.Where(x => x.Id == intake.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.DemoCapacity, 2));
var compatible = new DemoBooking { CompanyId = tenant, LeadId = first.Id, CourseId = course.Id, IntakeId = intake.Id,
    CounsellorId = next.Id, StartsAt = demo.StartsAt, EndsAt = demo.EndsAt, Location = demo.Location };
db.Add(compatible); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
preview = Json(await service.Preview(tenant, owner, staff.Id, default));
var request = new HandoverWrite(Guid.NewGuid(), preview.GetProperty("previewHash").GetString()!, next.Id);
async Task ConcurrentHandover()
{
    await using var concurrentDb = new AppDbContext(options);
    try { await new InstituteManager(concurrentDb, new CompanyAccessService(concurrentDb), config).Handover(tenant, owner, staff.Id, request, default); }
    catch (Exception ex) when (FollowUpApi.Common.DatabaseConflict.IsConcurrentWrite(ex)) { }
    catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "40001" or "23505" }) { }
    catch (PostgresException ex) when (ex.SqlState is "40001" or "40P01") { }
}
await Task.WhenAll(ConcurrentHandover(), ConcurrentHandover()); db.ChangeTracker.Clear();
Check(await db.StaffHandovers.CountAsync() == 1, "Concurrent handovers produce one audit");
Check(await db.DemoBookings.CountAsync(x => x.IntakeId == intake.Id && x.CounsellorId == next.Id && x.Outcome == "Booked") == 2, "F04 compatible group survives concurrent handover within capacity");
Check(await db.Leads.CountAsync(x => x.CompanyId == tenant && x.AssignedToUserId == next.Id) == 2, "Atomic transfer includes closed financial context");
Check(await db.LeadAssignmentEvents.CountAsync(x => x.CompanyId == tenant && x.PreviousUserId == staff.Id) == 2, "Assignment audit preserved");
Check(await db.DemoBookings.AnyAsync(x => x.Id == demo.Id && x.CounsellorId == next.Id && x.Version == 2), "Booked demo transferred with version event");
Check(await db.ReminderJobs.AnyAsync(x => x.Id == job.Id && x.State == "Cancelled"), "Obsolete sales reminder cancelled");
Check(await db.ReminderJobs.AnyAsync(x => x.Id == paymentJob.Id && x.State == "Pending" && x.RecipientId == owner), "Legitimate payment task retained with finance-permitted owner");
Check(await db.WhatsAppConversations.AnyAsync(x => x.Id == thread.Id && x.OwnerId == null), "Shared inbox returns to manager triage");
Check(!await db.BrowserPushSubscriptions.AnyAsync(x => x.Id == subscription.Id && x.Active), "Departed recipient push revoked");
Check(!await db.LinkCompanyUsers.AnyAsync(x => x.CompanyId == tenant && x.UserId == staff.Id && x.Status == "Active"), "Departing membership inactive");
Check(await db.LinkCompanyUsers.AnyAsync(x => x.CompanyId == other.Id && x.UserId == staff.Id && x.Status == "Active"), "Other institute membership unaffected");
await service.Handover(tenant, owner, staff.Id, request, default); db.ChangeTracker.Clear();
Check(await db.StaffHandovers.CountAsync() == 1, "Retry returns same handover audit");
await Reject(() => service.Handover(tenant, owner, staff.Id, request with { ReplacementUserId = owner }, default), 409, "Changed retry rejected");
Check(Json(await service.Memberships(staff.Id, default)).GetArrayLength() == 1, "Switcher excludes revoked membership");
preview = Json(await service.Preview(tenant, owner, next.Id, default));
await service.Handover(tenant, owner, next.Id, new(Guid.NewGuid(), preview.GetProperty("previewHash").GetString()!, null), default); db.ChangeTracker.Clear();
Check(await db.Leads.CountAsync(x => x.CompanyId == tenant && x.AssignedToUserId == null) == 2, "Unassigned fallback retains visible work");
Console.WriteLine($"Feature 14: {count} checks passed. Main application database was not changed.");
if (args.Contains("--serve"))
{
    config["urls"] = "http://127.0.0.1:55454";
    var b = WebApplication.CreateBuilder(); b.WebHost.UseUrls("http://127.0.0.1:55454"); b.Logging.ClearProviders();
    b.Services.AddSingleton<IConfiguration>(config); b.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs.ConnectionString));
    b.Services.AddScoped<ICompanyAccessService, CompanyAccessService>(); b.Services.AddScoped<InstituteManager>();
    
    b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions, QaAuth>("QA", _ => { }); b.Services.AddAuthorization();
    await using var app = b.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapInstituteEndpoints();
    app.MapGet("/assets/js/runtime-config.js", (HttpRequest req) => Results.Text("window.FollowUpRuntime=" + JsonSerializer.Serialize(new { environment = "development", apiBaseUrl = "http://" + req.Host }) + ";", "application/javascript"));
    var session = JsonSerializer.Serialize(new { access_token = owner.ToString(), expires_on = DateTime.UtcNow.AddHours(2), user = new { user_id = owner, name = "Isolated QA owner", company = "Isolated setup QA" }, companies = new[] { new { company_id = tenant, company_name = "Isolated setup QA", role = "Owner" } }, active_company_id = tenant });
    var scripts = new[] { "vendor/jquery/jquery.min.js", "assets/js/runtime-config.js", "assets/js/config.js", "assets/js/core/html.js", "assets/js/core/storage.js", "assets/js/core/api-client.js", "assets/js/core/router.js", "assets/js/components/toast.js", "assets/js/components/ui.js", "assets/js/components/app-shell.js", "assets/js/features/company/setup.js" };
    app.MapGet("/qa", () => Results.Content("<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>Institute setup isolated QA</title><link rel='stylesheet' href='/assets/css/tokens.css'><link rel='stylesheet' href='/assets/css/app.css'></head><body><div id='app'></div><div id='toast-root'></div><script>sessionStorage.setItem('followup.auth.session'," + JsonSerializer.Serialize(session) + ");</script>" + string.Concat(scripts.Select(s => "<script src='/" + s + "'></script>")) + "<script>FollowUp.router.register('/setup',{render:FollowUp.instituteSetup.render});FollowUp.router.start();</script></body></html>", "text/html", Encoding.UTF8));
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www")) });
    await app.StartAsync(); Console.WriteLine("Isolated UI: http://127.0.0.1:55454/qa#/setup"); await app.WaitForShutdownAsync();
}

sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ", ""), out var id)) return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "QA")), "QA")));
    }
}
