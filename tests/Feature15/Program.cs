using FollowUpApi.Features.Capture;
using FollowUpApi.Features.Education;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.Reporting;
using Microsoft.AspNetCore.DataProtection;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using FollowUpApi.Common;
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
var name = "followup_feature15_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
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

var course = new Course { CompanyId = tenant, CourseName = "Release QA course — long content for admissions counselling" };
var source = new LeadSource { CompanyId = tenant, SourceName = "Website QA" };
db.AddRange(course, source); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
var education = new EducationManager(db, access, config);
var intakeJson = JsonSerializer.SerializeToElement(await education.SaveIntake(tenant, owner, null, new(Guid.NewGuid(), course.Id, "Release intake", DateOnly.FromDateTime(DateTime.UtcNow), null, "Active", 2, 0), default));
var intake = intakeJson.GetProperty("Id").GetGuid();
var clock = new QaClock();
var capture = new CaptureManager(db, access, config, new EphemeralDataProtectionProvider(), clock);
await capture.Save(tenant, owner, null, new(0, "Release enquiry", "Isolated service journey", "QA Institute", "Contact me about this enquiry", source.Id, "Release QA", [course.Id], true, false, true, [new(null, "Admissions", [owner])]), default);
var form = await db.CaptureForms.AsNoTracking().SingleAsync();
var meta = Json(await capture.Public(form.PublicKey, default)); clock.Offset = TimeSpan.FromSeconds(3);
var input = new CaptureInput(Guid.NewGuid(), meta.GetProperty("challenge").GetString()!, "Release Student", "9876543210", course.Id, intake, "", "Self", true, "");
await capture.Submit(form.PublicKey, input, default); db.ChangeTracker.Clear();
await capture.Submit(form.PublicKey, input, default); db.ChangeTracker.Clear();
var lead = await db.Leads.AsNoTracking().SingleAsync();
Check(lead.AssignedToUserId == owner && lead.CourseId == course.Id, "Capture and assignment use actual services; duplicate event creates one enquiry");
var workspace = new WorkspaceManager(db, access, new FollowUpManager(db, access, NullLogger<FollowUpManager>.Instance, config), config);
await workspace.Record(tenant, owner, lead.Id, new(Guid.NewGuid(), lead.UpdatedOn ?? lead.CreatedOn, "Connected", "Call", "Manual QA conversation; no actual phone call", DateTimeOffset.UtcNow.AddDays(1)), default);
db.ChangeTracker.Clear();
var start = DateTimeOffset.UtcNow.AddDays(1);
var booking = Json(await education.Book(tenant, owner, null, new(Guid.NewGuid(), lead.Id, intake, owner, start, start.AddHours(1), "QA room", "Booked", 0), default));
var bookingId = booking.GetProperty("Id").GetGuid();
await education.Book(tenant, owner, bookingId, new(Guid.NewGuid(), lead.Id, intake, owner, start.AddDays(1), start.AddDays(1).AddHours(1), "QA room", "Booked", 1), default);
db.ChangeTracker.Clear();
Check(await db.EducationEvents.CountAsync(x => x.EntityId == bookingId) == 2, "Demo booking and rescheduling preserve events");
// Simulate elapsed time ONLY in this isolated fixture; no production clock or record is changed.
var past = DateTime.UtcNow.AddHours(-2);
await db.DemoBookings.Where(x => x.Id == bookingId).ExecuteUpdateAsync(s => s.SetProperty(x => x.StartsAt, past).SetProperty(x => x.EndsAt, past.AddHours(1)));
db.ChangeTracker.Clear();
var elapsedBooking = await db.DemoBookings.AsNoTracking().SingleAsync(x => x.Id == bookingId);
await education.Book(tenant, owner, bookingId, new(Guid.NewGuid(), lead.Id, intake, owner, elapsedBooking.StartsAt, elapsedBooking.EndsAt, "QA room", "Attended", 2), default);
db.ChangeTracker.Clear();
await education.SaveAdmission(tenant, owner, lead.Id, new(Guid.NewGuid(), lead.ApplicantId!.Value, intake, 2000000, false, null, 0), default); db.ChangeTracker.Clear();
var finance = new FinanceManager(db, access, config, new MerchantSettings(config));
await finance.Plan(tenant, owner, lead.Id, new(0, 100000, DateTimeOffset.UtcNow.AddDays(2)), default); db.ChangeTracker.Clear();
var account = await db.FeeAccounts.AsNoTracking().SingleAsync();
var payment = new ManualFee(Guid.NewGuid(), account.Version, "Receipt", 100000, null, "Cash", "QA-TOKEN", "Isolated manual token receipt, no real money", DateTimeOffset.UtcNow);
await finance.Manual(tenant, owner, lead.Id, payment, default); db.ChangeTracker.Clear();
await finance.Manual(tenant, owner, lead.Id, payment, default); db.ChangeTracker.Clear();
Check(await db.FeeEntries.CountAsync() == 1, "Lost-response retry records one manual token receipt");
var canonicalApplicant=new Applicant{CompanyId=tenant,Name="Reviewed release student identity"};db.Add(canonicalApplicant);await db.SaveChangesAsync();db.ChangeTracker.Clear();
var originalApplicant=await db.Applicants.AsNoTracking().SingleAsync(x=>x.Id==lead.ApplicantId);
var merged=await new ApplicantManager(db,access,config).DecideAsync(tenant,originalApplicant.Id,owner,new ApplicantDecisionRequest(canonicalApplicant.Id,originalApplicant.Version,canonicalApplicant.Version,"Isolated release same-person review",true),true,default);
Check(merged.Success,"Integrated journey merges applicant after token without losing enquiry/receipt");db.ChangeTracker.Clear();
var currentAdmission=await db.Admissions.AsNoTracking().SingleAsync();
await education.SaveAdmission(tenant, owner, lead.Id, new(Guid.NewGuid(), canonicalApplicant.Id, intake, 2000000, true, DateOnly.FromDateTime(DateTime.UtcNow), currentAdmission.Version), default); db.ChangeTracker.Clear();
Check((await db.Leads.SingleAsync()).NextFollowUpDate == null, "Confirmed admission closes obsolete sales schedule");
var totals = FinanceManager.Totals(await db.FeeAccounts.AsNoTracking().SingleAsync(), await db.FeeEntries.AsNoTracking().ToListAsync());
Check(totals.Net == 100000 && totals.Outstanding == 1900000, "INR 1000 token against INR 20000 commitment leaves INR 19000");
var today = DateOnly.FromDateTime(InstituteTime.Window(tenant, config, DateTime.UtcNow, db).LocalDate);
var report = await new OutcomeReports(db, access, config).Build(tenant, owner, new ReportFilter(today, today), default);
Check(report.Rows.Where(x => x.Metric == "collections").Sum(x => x.AmountPaise) == 100000 && report.Rows.Count(x => x.Metric == "admitted") == 1, "Owner report reconciles admission and manual collection");
await Reject(() => service.Checklist(Guid.NewGuid(), owner, default), 403, "Unrelated institute access denied");
var validConfig = new Dictionary<string,string?> {
 ["ConnectionStrings:DefaultConnection"]="Host=localhost;Database=qa",
 ["Cors:AllowedOrigins:0"]="https://crm.example.com", ["AllowedHosts"]="api.example.com",
 ["Reminders:KeyRingPath"]="C:/protected/keyring", ["DataProtection:CertificateThumbprint"]="QA-CONFIG-ONLY"
};
RuntimeConfiguration.Validate(new ConfigurationBuilder().AddInMemoryCollection(validConfig).Build(), false);
Check(true, "Explicit production configuration validates (certificate availability separate)");
foreach (var key in new[]{"AllowedHosts","Reminders:KeyRingPath","DataProtection:CertificateThumbprint"}) {
 var invalid = new Dictionary<string,string?>(validConfig) { [key] = "" };
 try { RuntimeConfiguration.Validate(new ConfigurationBuilder().AddInMemoryCollection(invalid).Build(),false); throw new Exception("Accepted missing "+key); }
 catch(InvalidOperationException) { Check(true,"Production rejects missing "+key); }
}
Directory.CreateDirectory("artifacts/release-qa");
var dump = Path.GetFullPath("artifacts/release-qa/" + name + ".dump");
async Task RunPg(string exe, params string[] arguments) {
 var file=OperatingSystem.IsWindows()?exe:Path.GetFileNameWithoutExtension(exe);
 var configured=Environment.GetEnvironmentVariable("FOLLOWUP_PG_BIN");
 var executable=string.IsNullOrWhiteSpace(configured)?file:Path.Combine(configured,file);
 var startInfo = new ProcessStartInfo(executable) { UseShellExecute=false, RedirectStandardError=true, RedirectStandardOutput=true, CreateNoWindow=true };
 foreach(var arg in arguments) startInfo.ArgumentList.Add(arg);
 startInfo.Environment["PGHOST"]=cs.Host; startInfo.Environment["PGPORT"]=cs.Port.ToString(); startInfo.Environment["PGUSER"]=cs.Username; startInfo.Environment["PGPASSWORD"]=cs.Password;
 using var process = Process.Start(startInfo)!; var err=process.StandardError.ReadToEndAsync(); var stdout=process.StandardOutput.ReadToEndAsync(); await process.WaitForExitAsync(); await Task.WhenAll(err,stdout);
 if(process.ExitCode!=0) throw new Exception(exe+" failed; exit "+process.ExitCode+" (details intentionally not logged)");
}
async Task<string> Fingerprint(string connectionString) {
 await using var connection = new NpgsqlConnection(connectionString); await connection.OpenAsync();
 var tables = new List<string>(); await using(var command=new NpgsqlCommand("SELECT tablename FROM pg_tables WHERE schemaname='public' ORDER BY tablename",connection)) await using(var reader=await command.ExecuteReaderAsync()) while(await reader.ReadAsync()) tables.Add(reader.GetString(0));
 var rows=new List<string>();
 foreach(var table in tables) { await using var command=new NpgsqlCommand("SELECT row_to_json(t)::text FROM public.\""+table.Replace("\"","\"\"")+"\" t",connection); await using var reader=await command.ExecuteReaderAsync(); while(await reader.ReadAsync()) rows.Add(table+":"+reader.GetString(0)); }
 rows.Sort(StringComparer.Ordinal); return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",rows))));
}
var before = await Fingerprint(cs.ConnectionString);
await RunPg("pg_dump.exe","--format=custom","--no-owner","--no-acl","--file",dump,"--dbname",name);
var restoredName = name + "_restored";
var adminCs = new NpgsqlConnectionStringBuilder(cs.ConnectionString) { Database="postgres" };
await using(var admin = new NpgsqlConnection(adminCs.ConnectionString)) { await admin.OpenAsync(); await using var command=new NpgsqlCommand("CREATE DATABASE \""+restoredName+"\"",admin); await command.ExecuteNonQueryAsync(); }
await RunPg("pg_restore.exe","--exit-on-error","--no-owner","--no-acl","--dbname",restoredName,dump);
var restoredCs=new NpgsqlConnectionStringBuilder(cs.ConnectionString) { Database=restoredName };
Check(before==await Fingerprint(restoredCs.ConnectionString),"pg_dump/pg_restore: every public table row reconciles by SHA256");
await using(var restored=new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(restoredCs.ConnectionString).Options)) {
 Check(!(await restored.Database.GetPendingMigrationsAsync()).Any(),"Restored migration history complete");
 Check(await restored.Leads.CountAsync()==1 && await restored.FeeEntries.CountAsync()==1 && await restored.ReminderSignals.AnyAsync(x=>x.ProcessedOn==null),"Restart retains enquiry, receipt and durable pending signals");
}
// Exercise the actual application entry point against the isolated database, never the user's database.
var apiStart = new ProcessStartInfo("dotnet") { UseShellExecute=false, CreateNoWindow=true, RedirectStandardOutput=true, RedirectStandardError=true };
apiStart.ArgumentList.Add(Path.GetFullPath("bin/Release/net10.0/FollowUpApi.dll"));
apiStart.ArgumentList.Add("--urls"); apiStart.ArgumentList.Add("http://127.0.0.1:55455");
apiStart.Environment["ASPNETCORE_ENVIRONMENT"]="Development";
apiStart.Environment["DOTNET_ENVIRONMENT"]="Development";
apiStart.Environment["ConnectionStrings__DefaultConnection"]=cs.ConnectionString;
apiStart.Environment["Recovery__DeliveryMode"]="Disabled";
apiStart.Environment["Cors__AllowedOrigins__0"]="http://127.0.0.1:55456";
apiStart.Environment["Reminders__KeyRingPath"]=Path.GetFullPath("artifacts/release-qa/"+name+"-keys");
apiStart.Environment["Jwt__Key"]="Isolated-Feature15-QA-key-not-for-production-000000";
apiStart.Environment["Jwt__Issuer"]="Feature15QA"; apiStart.Environment["Jwt__Audience"]="Feature15QA";
// This isolated database has no provider accounts/subscriptions, so real background workers can
// run without any external recipient, payment or push request.
foreach(var worker in new[]{"Reminders","Payments","WhatsApp","Automations"}) apiStart.Environment[worker+"__WorkerEnabled"]="true";
using(var process=Process.Start(apiStart)!) {
 var apiOutput=process.StandardOutput.ReadToEndAsync(); var apiErrors=process.StandardError.ReadToEndAsync();
 try {
  using var http=new HttpClient { BaseAddress=new Uri("http://127.0.0.1:55455"), Timeout=TimeSpan.FromSeconds(30) };
  bool alive=false;
  for(int attempt=0;attempt<40 && !process.HasExited;attempt++) { try { alive=(await http.GetAsync("/health/live")).IsSuccessStatusCode; if(alive) break; } catch(HttpRequestException) {} await Task.Delay(250); }
  Check(alive,"Actual API entry point starts with isolated configuration");
  bool ready=false;
  for(int attempt=0;attempt<3;attempt++) { ready=(await http.GetAsync("/health/ready")).IsSuccessStatusCode; if(ready) break; await Task.Delay(250); }
  Check(ready,"HTTP readiness verifies database and migrations after cold start");
  for(int attempt=0;attempt<100 && await db.ReminderSignals.AsNoTracking().AnyAsync(x=>x.ProcessedOn==null);attempt++)await Task.Delay(250);
  Check(!await db.ReminderSignals.AsNoTracking().AnyAsync(x=>x.ProcessedOn==null),"Actual hosted reminder worker processes committed durable signals");
  Check((int)(await http.GetAsync($"/api/companies/{tenant}/operations")).StatusCode==401,"Operations requires authentication");
  using var preflight=new HttpRequestMessage(HttpMethod.Options,"/api/auth/login"); preflight.Headers.Add("Origin","http://localhost:5173"); preflight.Headers.Add("Access-Control-Request-Method","POST");
  var cors=await http.SendAsync(preflight); Check(cors.Headers.Contains("Access-Control-Allow-Origin"),"Known development origin passes CORS");
  using var foreign=new HttpRequestMessage(HttpMethod.Options,"/api/auth/login"); foreign.Headers.Add("Origin","https://untrusted.example.invalid"); foreign.Headers.Add("Access-Control-Request-Method","POST");
  Check(!(await http.SendAsync(foreign)).Headers.Contains("Access-Control-Allow-Origin"),"Unknown origin receives no CORS grant");
  var invalid=await http.PostAsync("/api/auth/login",new StringContent("{",Encoding.UTF8,"application/json")); Check((int)invalid.StatusCode==400,"Malformed JSON returns structured 400");
  var login=await http.PostAsJsonAsync("/api/auth/login",new { identification="setup@example.invalid", password="Strong-QA-Password42!" });
  Check(login.IsSuccessStatusCode,"Real login endpoint accepts isolated owner");
  var loginJson=await login.Content.ReadFromJsonAsync<JsonElement>();
  var token=loginJson.GetProperty("data").GetProperty("access_token").GetString(); http.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",token);
  Check((await http.GetAsync($"/api/companies/{tenant}/operations")).IsSuccessStatusCode,"Owner reads operations through session-validated API");
  Check((int)(await http.GetAsync($"/api/companies/{Guid.NewGuid()}/operations")).StatusCode==403,"Operations rejects foreign tenant");
  await db.AppUsers.Where(x=>x.Id==owner).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.SecurityVersion,x=>x.SecurityVersion+1));
  Check((int)(await http.GetAsync($"/api/companies/{tenant}/operations")).StatusCode==401,"Previously issued JWT rejected after session revocation");
  if (args.Contains("--serve"))
  {
   var webRoot=Path.GetFullPath("frontend/followup_app/www");
   var uiBuilder=WebApplication.CreateBuilder(new WebApplicationOptions { WebRootPath=webRoot });
   uiBuilder.Logging.ClearProviders();
   uiBuilder.WebHost.UseUrls("http://127.0.0.1:55456");
   await using var ui=uiBuilder.Build();
   ui.Use(async(context,next)=>{
    if(context.Request.Path=="/assets/js/runtime-config.js") {
     context.Response.ContentType="application/javascript";context.Response.Headers.CacheControl="no-store";
     await context.Response.WriteAsync("window.FollowUpRuntime={environment:'development',apiBaseUrl:'http://127.0.0.1:55455'};");return;
    }
    await next();
   });
   ui.UseDefaultFiles();ui.UseStaticFiles();
   Console.WriteLine("ISOLATED UI: http://127.0.0.1:55456/#/login — synthetic owner setup@example.invalid; no real provider calls enabled.");
   await ui.RunAsync();
  }
 } finally { if(!process.HasExited) process.Kill(entireProcessTree:true); await process.WaitForExitAsync(); await Task.WhenAll(apiOutput,apiErrors); }
}
Console.WriteLine("RELEASE EVIDENCE: "+count+" checks; isolated database "+name+"; restore "+restoredName+"; backup "+dump+". Manual communication/collection only. No real provider call.");
sealed class QaClock : TimeProvider { public TimeSpan Offset {get;set;} public override DateTimeOffset GetUtcNow()=>DateTimeOffset.UtcNow+Offset; }

