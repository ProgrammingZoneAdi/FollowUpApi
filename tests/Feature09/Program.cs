using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Capture;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

int checks = 0;
void Check(bool value, string label) { if (!value) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddInMemoryCollection(new Dictionary<string,string?> { ["Capture:PublicFrontendUrl"] = "http://localhost:5173" }).Build();
var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (cs.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only isolated local QA is allowed.");
cs.Database = "postgres";
var name = "followup_feature09_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using (var c = new NpgsqlConnection(cs.ConnectionString)) { await c.OpenAsync(); await using var cmd = new NpgsqlCommand("CREATE DATABASE \"" + name + "\"", c); await cmd.ExecuteNonQueryAsync(); }
cs.Database = name; Console.WriteLine("Retained isolated QA database: " + name);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db = new AppDbContext(options);
await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "All migrations apply in isolated database");
await db.Database.MigrateAsync();
Check(await db.CaptureEvents.CountAsync() == 0, "Migration rerun is safe");
var clock = new TestClock(); var protection = new EphemeralDataProtectionProvider();
CaptureManager Manager(AppDbContext d) => new(d, new CompanyAccessService(d), config, protection, clock);
JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
async Task Denied(Func<Task<object>> action, int status, string label) { try { await action(); throw new Exception(label); } catch (WorkspaceException ex) when (ex.Status == status) { Check(true, label); } finally { db.ChangeTracker.Clear(); } }
var tenant = new Company { CompanyName = "QA Learning Institute" };
var other = new Company { CompanyName = "Other institute" };
var owner = new AppUser { Name = "QA Owner", Email = "f9owner@example.invalid", Mobile = "9990900001" };
var staff = new AppUser { Name = "QA Counsellor", Email = "f9staff@example.invalid", Mobile = "9990900002" };
var member = new LinkCompanyUser { CompanyId = tenant.Id, UserId = staff.Id, Role = "Counsellor" };
var course = new Course { CompanyId = tenant.Id, CourseName = "Mathematics — foundation and advanced preparation" };
var course2 = new Course { CompanyId = tenant.Id, CourseName = "Science" };
var foreign = new Course { CompanyId = other.Id, CourseName = "Private course" };
var source = new LeadSource { CompanyId = tenant.Id, SourceName = "Website enquiry" };
db.AddRange(tenant, other, owner, staff, member, course, course2, foreign, source, new LinkCompanyUser { CompanyId = tenant.Id, UserId = owner.Id, Role = "Owner" });
await db.SaveChangesAsync();
var intake = new CourseIntake { CompanyId = tenant.Id, CourseId = course.Id, Name = "December intake", StartsOn = new DateOnly(2026,12,1) };
db.Add(intake); await db.SaveChangesAsync();
var write = new FormWrite(0, "Find your next course", "Tell us what you want to learn. Our counselling team will help you choose.", "QA Learning Institute", "I permit the institute to contact me about this enquiry.", source.Id, "Winter admissions", [course.Id,course2.Id], true, true, true, [new(null,"Admissions team",[staff.Id])]);
await Denied(() => Manager(db).Save(tenant.Id, staff.Id, null, write, default), 403, "Counsellor cannot configure capture");
await Denied(() => Manager(db).Save(other.Id, owner.Id, null, write, default), 403, "Cross-tenant owner denied");
await Denied(() => Manager(db).Save(tenant.Id, owner.Id, null, write with { CourseIds = [foreign.Id] }, default), 400, "Foreign course configuration denied");
await Manager(db).Save(tenant.Id, owner.Id, null, write, default); db.ChangeTracker.Clear();
var form = await db.CaptureForms.AsNoTracking().SingleAsync();
var meta = Json(await Manager(db).Public(form.PublicKey, default));
Check(!meta.ToString().Contains(tenant.Id.ToString()) && !meta.ToString().Contains(staff.Id.ToString()), "Public metadata exposes neither tenant nor staff identifiers");
var challenge = meta.GetProperty("challenge").GetString()!; clock.Offset += TimeSpan.FromSeconds(3);
var input = new CaptureInput(Guid.NewGuid(), challenge, "QA Student", "9876543210", course.Id, intake.Id, "", "Parent", true, "");
await Manager(db).Submit(form.PublicKey, input, default); db.ChangeTracker.Clear();
var first = await db.Leads.SingleAsync();
Check(first.CompanyId == tenant.Id && first.CourseId == course.Id && first.IntakeId == intake.Id && first.AssignedToUserId == staff.Id, "Capture creates correct tenant/course/intake/assignee");
Check(first.NextFollowUpDate == null && first.Status == "New", "New enquiry remains visible as unscheduled work");
var captured = await db.CaptureEvents.SingleAsync();
Check(captured.Campaign == "Winter admissions" && captured.SourceId == source.Id && captured.ConsentRecordedOn != null, "Original attribution and contact permission retained");
Check(await db.ReminderJobs.CountAsync(x => x.SourceKind == "Capture" && x.Purpose == "Arrival" && x.RecipientId == staff.Id) == 1, "Arrival notification committed with enquiry");
db.ChangeTracker.Clear();
async Task Submit(CaptureInput r) { await using var d = new AppDbContext(options); await Manager(d).Submit(form.PublicKey, r, default); }
await Task.WhenAll(Submit(input), Submit(input));
Check(await db.Leads.CountAsync() == 1, "Concurrent replay creates no extra enquiry");
await Denied(() => Manager(db).Submit(form.PublicKey, input with { Name = "Changed" }, default), 409, "Conflicting replay cannot replace original payload");
Check(await db.CaptureAudits.AnyAsync(x => x.Action == "Conflicting replay"), "Conflicting replay audited");
var repeat = input with { EventKey = Guid.NewGuid(), Phone = "+91 98765 43210", CourseId = course2.Id, IntakeId = null };
await Task.WhenAll(Submit(repeat), Submit(repeat));
Check(await db.Leads.CountAsync() == 2 && await db.Applicants.CountAsync() == 2 && await db.ContactPoints.CountAsync() == 1, "New course shares canonical contact but never auto-merges applicants");
await Submit(repeat with { EventKey = Guid.NewGuid(), Name = "QA Sibling" });
Check(await db.Applicants.CountAsync() == 3 && await db.ContactPoints.CountAsync() == 1, "Siblings intentionally retain separate applicant identities");
await Denied(() => Manager(db).Submit(form.PublicKey, input with { EventKey = Guid.NewGuid(), CourseId = foreign.Id }, default), 400, "Tampered course rejected");
var rejected = await db.CaptureEvents.AsNoTracking().SingleAsync(x => x.State == "Rejected");
Check(rejected.LeadId == null, "Rejected event retained without creating lead");
await Denied(() => Manager(db).Recover(tenant.Id, owner.Id, rejected.Id, new(rejected.Version - 1, "Retry", input, "Correct course"), default), 409, "Stale recovery rejected");
await Manager(db).Recover(tenant.Id, owner.Id, rejected.Id, new(rejected.Version, "Retry", input, "Submitter confirmed intended course"), default); db.ChangeTracker.Clear();
await Manager(db).Recover(tenant.Id, owner.Id, rejected.Id, new(rejected.Version, "Retry", input, "Repeated recovery"), default); db.ChangeTracker.Clear();
Check(await db.Leads.CountAsync() == 4 && (await db.CaptureEvents.SingleAsync(x => x.Id == rejected.Id)).OriginalJson == rejected.OriginalJson, "Recovery is idempotent and preserves original evidence");
await Denied(() => Manager(db).Submit(form.PublicKey, input with { EventKey = Guid.NewGuid(), ContactPermission = false }, default), 400, "Missing permission rejected");
var noConsent = await db.CaptureEvents.AsNoTracking().SingleAsync(x => !x.ContactPermission);
await Denied(() => Manager(db).Recover(tenant.Id, owner.Id, noConsent.Id, new(noConsent.Version, "Retry", input, "Attempt fabricated consent"), default), 400, "Owner cannot manufacture submitter permission");
await Denied(() => Manager(db).Submit(form.PublicKey, input with { EventKey = Guid.NewGuid(), Website = "spam" }, default), 400, "Honeypot event rejected");
await Denied(() => Manager(db).Submit(form.PublicKey, input with { EventKey = Guid.NewGuid(), Challenge = "tampered" }, default), 400, "Tampered challenge rejected");
clock.Offset += TimeSpan.FromHours(3);
await Denied(() => Manager(db).Submit(form.PublicKey, input with { EventKey = Guid.NewGuid() }, default), 400, "Expired challenge rejected");
var fresh = Json(await Manager(db).Public(form.PublicKey, default)).GetProperty("challenge").GetString()!; clock.Offset += TimeSpan.FromSeconds(3);
var disabled = await db.LinkCompanyUsers.SingleAsync(x => x.Id == member.Id); disabled.Status = "Inactive"; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await Submit(input with { EventKey = Guid.NewGuid(), Challenge = fresh });
Check(await db.Leads.CountAsync(x => x.AssignedToUserId == null) == 1 && await db.ReminderJobs.AnyAsync(x => x.SourceKind == "Capture" && x.RecipientId == owner.Id), "Unavailable assignee falls back to unassigned owner arrival");
Check((await Manager(db).Qr(form.PublicKey, default)).Contains("<svg"), "Local shareable QR SVG generated");
await Denied(() => Manager(db).Events(tenant.Id, staff.Id, 1, default), 403, "Counsellor cannot read rejected-event personal data");
await Denied(() => Manager(db).Save(tenant.Id, owner.Id, form.Id, write with { Rules = [] }, default), 409, "Stale form version rejected");

Check(!await db.WhatsAppConversations.AnyAsync(), "Generic-only contact permission never creates WhatsApp consent");
await Manager(db).Save(tenant.Id, owner.Id, form.Id, write with { Version = form.Version, AllowWhatsApp = true, Rules = [] }, default); db.ChangeTracker.Clear();
var waChallenge = Json(await Manager(db).Public(form.PublicKey, default)).GetProperty("challenge").GetString()!; clock.Offset += TimeSpan.FromSeconds(3);
db.Add(new WhatsAppAccount { CompanyId = tenant.Id, Enabled = true, SyncedAt = DateTime.UtcNow, TemplatesJson = "[]" });
db.Add(new AutomationRule { CompanyId = tenant.Id, Flow = "Acknowledgement", Purpose = "Utility", Enabled = true, CreatedBy = owner.Id, TimeZone = "Asia/Kolkata", StartHour = 0, EndHour = 24 });
await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var permitted = input with { EventKey = Guid.NewGuid(), Challenge = waChallenge, Phone = "9876543211", WhatsAppPermission = true };
await Submit(permitted); await Submit(permitted); db.ChangeTracker.Clear();
var waCapture = await db.CaptureEvents.AsNoTracking().SingleAsync(x => x.EventKey == permitted.EventKey);
var waConversation = await db.WhatsAppConversations.AsNoTracking().SingleAsync();
Check(await db.AutomationRuns.CountAsync(x => x.LeadId == waCapture.LeadId) == 1 && await db.WhatsAppConsents.CountAsync() == 1, "First permitted capture atomically schedules one acknowledgement, replay deduplicated");
Check(waCapture.WhatsAppConsentText == CaptureManager.WhatsAppWording && waCapture.WhatsAppRecipient == "919876543211" && waConversation.OwnerId == null, "Exact consent wording/recipient retained; shared thread remains manager triage");
await db.WhatsAppConversations.ExecuteUpdateAsync(x => x.SetProperty(c => c.BroadOptOut, true));
await Submit(permitted with { EventKey = Guid.NewGuid(), Name = "Sibling after withdrawal" }); db.ChangeTracker.Clear();
Check(await db.WhatsAppConsents.CountAsync() == 1 && await db.AutomationRuns.CountAsync() == 1 && await db.CaptureEvents.AnyAsync(x => x.WhatsAppResult.Contains("previous withdrawal")), "New sibling enquiry preserves recipient-wide withdrawal and stays usable");
await db.WhatsAppAccounts.ExecuteUpdateAsync(x => x.SetProperty(a => a.Enabled, false));
await Submit(permitted with { EventKey = Guid.NewGuid(), Phone = "9876543212" }); db.ChangeTracker.Clear();
Check(await db.CaptureEvents.AnyAsync(x => x.WhatsAppResult.Contains("enable the WhatsApp")) && await db.AutomationRuns.CountAsync() == 1, "Disabled integration records explicit consent without fake queued delivery");
Check(!await db.WhatsAppConversations.AnyAsync(x => x.CompanyId == other.Id), "Capture WhatsApp bridge is tenant isolated");

var repairConsent = permitted with { EventKey = Guid.NewGuid(), CourseId = foreign.Id };
await Denied(() => Manager(db).Submit(form.PublicKey, repairConsent, default), 400, "Invalid permitted capture retained for review");
var repairEvent = await db.CaptureEvents.AsNoTracking().SingleAsync(x => x.EventKey == repairConsent.EventKey);
await Manager(db).Recover(tenant.Id, owner.Id, repairEvent.Id, new(repairEvent.Version, "Retry", repairConsent with { CourseId = course.Id, Phone = "9876543213", WhatsAppPermission = false }, "Correct course and contact without transferring channel consent"), default);
db.ChangeTracker.Clear();
Check(!await db.WhatsAppConversations.AnyAsync(x => x.Recipient == "919876543213") &&
    (await db.CaptureEvents.SingleAsync(x => x.Id == repairEvent.Id)).WhatsAppPermission,
    "Recovery retains original evidence but never transfers withdrawn effective permission to a corrected number");

var b = WebApplication.CreateBuilder(); b.WebHost.UseUrls("http://127.0.0.1:0"); b.Logging.ClearProviders();
b.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs.ConnectionString));
b.Services.AddSingleton<IConfiguration>(config); b.Services.AddSingleton<TimeProvider>(clock); b.Services.AddSingleton<IDataProtectionProvider>(protection);
b.Services.AddScoped<ICompanyAccessService,CompanyAccessService>(); b.Services.AddScoped<CaptureManager>();
b.Services.AddAccountRateLimits(); b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions,QaAuth>("QA", _ => {}); b.Services.AddAuthorization();
await using var app = b.Build(); app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.MapCaptureEndpoints();
app.MapGet("/assets/js/runtime-config.js", (HttpRequest req) => Results.Text("window.FollowUpRuntime=" + JsonSerializer.Serialize(new { environment="development", apiBaseUrl="http://"+req.Host }) + ";", "application/javascript"));
var session = JsonSerializer.Serialize(new { access_token=owner.Id.ToString(), expires_on=DateTime.UtcNow.AddHours(2), user=new { user_id=owner.Id,name="QA owner" }, companies=new[] { new { company_id=tenant.Id,company_name="Isolated capture QA",role="Owner" } }, active_company_id=tenant.Id });
app.MapGet("/qa", () => Results.Content("<!doctype html><title>Feature09 isolated QA</title><h1>Isolated capture testing</h1><p>Test authentication and isolated data only.</p><a href='/index.html#/enquire?form="+form.PublicKey+"'>Public enquiry form</a><button id='enter'>Open owner workspace</button><script>document.getElementById('enter').onclick=()=>{sessionStorage.setItem('followup.auth.session',"+JsonSerializer.Serialize(session)+");location.href='/index.html#/capture';};</script>", "text/html"));
app.UseStaticFiles(new StaticFileOptions { FileProvider=new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www")) });
await app.StartAsync(); var url=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single(); config["Capture:PublicFrontendUrl"]=url;
using var http = new HttpClient { BaseAddress=new Uri(url) };
var endpoint="/api/public/enquiry-forms/"+form.PublicKey;
var httpMeta=await http.GetFromJsonAsync<JsonElement>(endpoint+"/"); clock.Offset+=TimeSpan.FromSeconds(3);
var httpInput=input with { EventKey=Guid.NewGuid(),Challenge=httpMeta.GetProperty("data").GetProperty("challenge").GetString()! };
Check((await http.PostAsJsonAsync(endpoint+"/submissions",httpInput)).IsSuccessStatusCode,"Actual anonymous HTTP submission succeeds");
var malicious=JsonSerializer.SerializeToNode(httpInput,new JsonSerializerOptions(JsonSerializerDefaults.Web))!; malicious["companyId"]=other.Id;
Check((int)(await http.PostAsJsonAsync(endpoint+"/submissions",malicious)).StatusCode==400,"HTTP contract rejects client CompanyId injection");
Check((int)(await http.GetAsync($"/api/companies/{tenant.Id}/capture/events")).StatusCode==401,"Anonymous caller cannot read owner review log");
http.DefaultRequestHeaders.Authorization=new("Bearer",owner.Id.ToString());
Check((await http.GetAsync($"/api/companies/{tenant.Id}/capture/events")).IsSuccessStatusCode,"Owner HTTP health projection executes");
Console.WriteLine($"PASS {checks} Feature09 checks. Main application database untouched. External deployment and physical QR scan not tested.");
if(args.Contains("--serve")){Console.WriteLine("Isolated Feature09 UI: "+url+"/qa");await app.WaitForShutdownAsync();}

sealed class TestClock : TimeProvider { public TimeSpan Offset; public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UtcNow+Offset; }
sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
{
 protected override Task<AuthenticateResult> HandleAuthenticateAsync(){
  if(!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ",""),out var actor))return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
  return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,actor.ToString())],"QA")),"QA")));
 }
}
