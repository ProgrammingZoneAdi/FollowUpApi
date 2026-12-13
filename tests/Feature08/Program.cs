using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Reminders;
using FollowUpApi.Features.Workspace;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Security.Claims;
using System.Text.Encodings.Web;
using FollowUpApi.Common;
using FollowUpApi.Domain.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

int checks=0;
void Check(bool value,string label){if(!value)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
var config=new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddEnvironmentVariables().Build();
var clock=new TestClock(); var push=new TestPush(); var protection=new EphemeralDataProtectionProvider();
var hours=new ReminderSettings();
Check(ReminderRules.NextOpen(new DateTime(2026,12,6,18,40,0,DateTimeKind.Utc),"Asia/Kolkata",hours)==new DateTime(2026,12,7,3,30,0,DateTimeKind.Utc),"IST midnight waits for Monday 09:00");
Check(ReminderRules.Validate(new ReminderSettings{DaysMask=0})!=null,"Empty working days rejected");
Check(!WebPushTransport.AllowedEndpoint("https://127.0.0.1/private",config),"Push SSRF loopback rejected");
Check(!WebPushTransport.AllowedEndpoint("https://fcm.googleapis.com.evil.invalid/send",config),"Push host suffix spoof rejected");
if(!args.Contains("--database")){Console.WriteLine($"PASS {checks} rules only");return;}
var cs=new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if(cs.Host is not ("localhost" or "127.0.0.1" or "::1"))throw new Exception("Isolated local database only");
cs.Database="postgres";var name="followup_feature08_qa_"+DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using(var c=new NpgsqlConnection(cs.ConnectionString)){await c.OpenAsync();await using var cmd=new NpgsqlCommand("CREATE DATABASE \""+name+"\"",c);await cmd.ExecuteNonQueryAsync();}
cs.Database=name;Console.WriteLine("Retained isolated QA database: "+name);
var options=new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db=new AppDbContext(options);
await db.GetService<IMigrator>().MigrateAsync("20261204152931_EducationWorkflow");
// Seed the historical schema explicitly; today's Company model has additive setup columns.
var legacyTenant=new Company{CompanyName="Legacy migration QA"};
await db.Database.ExecuteSqlInterpolatedAsync($"""
 INSERT INTO "Companies" ("Id","CompanyName","OwnerName","Mobile","Email","Status","CreatedOn","IsDeleted")
 VALUES ({legacyTenant.Id},'Legacy migration QA','','','','Active',{DateTime.UtcNow},false)
 """);
var legacyId=Guid.NewGuid();
await db.Database.ExecuteSqlInterpolatedAsync($"""
 INSERT INTO "Leads" ("Id","CompanyId","LeadName","Mobile","Email","Status","Priority","LostReason","NextFollowUpDate","CreatedOn","IsDeleted")
 VALUES ({legacyId},{legacyTenant.Id},'Legacy scheduled','','','Follow-up','Normal','',{clock.Utc.UtcDateTime},{clock.Utc.UtcDateTime},false)
 """);
await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(),"All migrations applied in isolated database");
Check(await db.Leads.AnyAsync(x=>x.Id==legacyId) && await db.ReminderSignals.CountAsync(x=>x.SourceId==legacyId)==1,"Migration backfills existing deadline without replacing lead ID");
await db.Database.MigrateAsync();
Check(await db.ReminderSignals.CountAsync(x=>x.SourceId==legacyId)==1,"Migration rerun does not duplicate backfill");
ReminderEngine Engine(AppDbContext d)=>new(d,new CompanyAccessService(d),config,clock,protection,push);
ReminderManager Manager(AppDbContext d)=>new(d,new CompanyAccessService(d),Engine(d),config,push,new ReminderWorkerHealth());
var tenant=new Company{CompanyName="QA Reminders"};var other=new Company{CompanyName="Other"};
var owner=new AppUser{Name="QA Owner",Email="f8owner@example.invalid",Mobile="9990800001"};
var staff=new AppUser{Name="QA Counsellor",Email="f8staff@example.invalid",Mobile="9990800002"};
var course=new Course{CompanyId=tenant.Id,CourseName="QA Maths"};
db.AddRange(tenant,other,owner,staff,course);
var membership=new LinkCompanyUser{CompanyId=tenant.Id,UserId=staff.Id,Role="Counsellor"};
db.AddRange(membership,new LinkCompanyUser{CompanyId=tenant.Id,UserId=owner.Id,Role="Owner"},
 new ReminderSettings{CompanyId=tenant.Id,StartHour=0,EndHour=24,DaysMask=127});
await db.SaveChangesAsync();
var lead=new Lead{CompanyId=tenant.Id,LeadName="QA student",CourseId=course.Id,AssignedToUserId=staff.Id,NextFollowUpDate=clock.Utc.UtcDateTime.AddMinutes(-5)};
db.Leads.Add(lead);await db.SaveChangesAsync();
Check(await db.ReminderSignals.CountAsync(x=>x.CompanyId==tenant.Id)==1 && lead.ReminderVersion==1,"Business write and versioned outbox committed together");
await using(var tx=await db.Database.BeginTransactionAsync()){
 var rollback=new Lead{CompanyId=tenant.Id,LeadName="Rollback",NextFollowUpDate=clock.Utc.UtcDateTime};
 db.Leads.Add(rollback);await db.SaveChangesAsync();await tx.RollbackAsync();
}
db.ChangeTracker.Clear();
Check(await db.Leads.CountAsync(x=>x.CompanyId==tenant.Id)==1 && await db.ReminderSignals.CountAsync(x=>x.CompanyId==tenant.Id)==1,"Rolled-back business write leaves no outbox work");
await using(var restarted=new AppDbContext(options)){while(await Engine(restarted).ExpandOne(default)){}}
Check(await db.ReminderJobs.CountAsync()==2,"Fresh process/context expands durable due and owner escalation");
async Task<(Guid Id,Guid Lease)?> Claim(){await using var d=new AppDbContext(options);return await Engine(d).Claim(default);}
var claims=await Task.WhenAll(Claim(),Claim());
Check(claims.Count(x=>x.HasValue)==1,"Concurrent workers cannot claim same due job");
var first=claims.Single(x=>x.HasValue)!.Value;
clock.Utc=clock.Utc.AddMinutes(3);
var reclaimed=await Claim();Check(reclaimed.HasValue && reclaimed.Value.Id==first.Id && reclaimed.Value.Lease!=first.Lease,"Expired lease reclaimed after restart");
await Engine(db).Deliver(first.Id,first.Lease,default);
Check(!await db.ReminderJobs.AnyAsync(x=>x.State=="Delivered"),"Old lease cannot deliver");
db.ChangeTracker.Clear();
var sub=new BrowserPushSubscription{CompanyId=tenant.Id,UserId=staff.Id,SecurityVersion=staff.SecurityVersion,EndpointHash="QA",ProtectedJson=Engine(db).Protector.Protect(JsonSerializer.Serialize(new BrowserSubscription("https://fcm.googleapis.com/qa","test","test")))};
db.BrowserPushSubscriptions.Add(sub);await db.SaveChangesAsync();
await Engine(db).Deliver(reclaimed!.Value.Id,reclaimed.Value.Lease,default);
await Engine(db).Deliver(reclaimed.Value.Id,reclaimed.Value.Lease,default);
Check(await db.ReminderAudits.CountAsync(x=>x.Action=="In-app delivery")==1 && await db.ReminderPushAttempts.CountAsync()==1,"Duplicate delivery produces one notification and attempt");
db.ChangeTracker.Clear();
await using(var sendA=new AppDbContext(options))await using(var sendB=new AppDbContext(options))
 await Task.WhenAll(Engine(sendA).SendOne(default),Engine(sendB).SendOne(default));
Check(push.Sends==1 && (await db.ReminderPushAttempts.SingleAsync()).State=="Accepted","Test provider acceptance recorded separately from display");
db.ChangeTracker.Clear();
// Simulate crash after provider acceptance but before its result was durably recorded.
var attempt=await db.ReminderPushAttempts.SingleAsync();
attempt.State="Dispatching";attempt.LeaseId=Guid.NewGuid();attempt.LeaseUntil=clock.Utc.UtcDateTime.AddSeconds(-1);await db.SaveChangesAsync();db.ChangeTracker.Clear();
await Engine(db).SendOne(default);await Engine(db).SendOne(default);
Check(push.Sends==1 && (await db.ReminderPushAttempts.SingleAsync()).State=="Unknown","Unknown dispatch outcome never blindly resends");
db.ChangeTracker.Clear();
attempt=await db.ReminderPushAttempts.AsNoTracking().SingleAsync();
var receipt=Engine(db).Protector.Unprotect(attempt.ProtectedReceipt);
Check(await Manager(db).Receipt(new(receipt,true),default)!=null,"Late browser receipt reconciles unknown outcome");
db.ChangeTracker.Clear();
Check((await db.ReminderPushAttempts.SingleAsync()).State=="Displayed","Display acknowledgement distinct from user read");
db.ChangeTracker.Clear();
var job=await db.ReminderJobs.AsNoTracking().SingleAsync(x=>x.Purpose=="Due");
await Manager(db).Act(tenant.Id,staff.Id,job.Id,"snooze",new(job.Version,clock.Utc.AddMinutes(30)),default);
db.ChangeTracker.Clear();
Check((await db.Leads.SingleAsync(x=>x.Id==lead.Id)).NextFollowUpDate==lead.NextFollowUpDate,"Snooze does not alter enquiry schedule");
Check(await Manager(db).Receipt(new(receipt),default)==null,"Old generation push suppressed after snooze");
db.ChangeTracker.Clear();
try{await Manager(db).List(other.Id,staff.Id,1,default);throw new Exception("Tenant leaked");}catch(WorkspaceException ex)when(ex.Status==403){Check(true,"Cross-tenant notification denied");}
try{await Manager(db).SaveSettings(tenant.Id,staff.Id,new(1,9,18,126,30,1440,true),default);throw new Exception("Role leaked");}catch(WorkspaceException ex)when(ex.Status==403){Check(true,"Counsellor cannot change institute preferences");}
db.ChangeTracker.Clear();
var changed=await db.Leads.SingleAsync(x=>x.Id==lead.Id);changed.NextFollowUpDate=clock.Utc.UtcDateTime.AddDays(1);await db.SaveChangesAsync();db.ChangeTracker.Clear();
while(await Engine(db).ExpandOne(default)){}
Check(await db.ReminderJobs.CountAsync(x=>x.State=="Cancelled")==2,"Reschedule cancels old due and escalation versions");
var intake=new CourseIntake{CompanyId=tenant.Id,CourseId=course.Id,Name="QA intake",StartsOn=new DateOnly(2026,12,1)};
db.Add(intake);await db.SaveChangesAsync();
var demo=new DemoBooking{CompanyId=tenant.Id,LeadId=lead.Id,CourseId=course.Id,IntakeId=intake.Id,CounsellorId=staff.Id,StartsAt=clock.Utc.UtcDateTime.AddMinutes(10),EndsAt=clock.Utc.UtcDateTime.AddMinutes(40),Location="QA"};
db.Add(demo);await db.SaveChangesAsync();db.ChangeTracker.Clear();while(await Engine(db).ExpandOne(default)){}
var demoClaim=await Engine(db).Claim(default);Check(demoClaim.HasValue,"Demo lead-time reminder queued");
var cancel=await db.DemoBookings.SingleAsync();cancel.Outcome="Cancelled";cancel.Version++;await db.SaveChangesAsync();db.ChangeTracker.Clear();
await Engine(db).Deliver(demoClaim!.Value.Id,demoClaim.Value.Lease,default);
Check((await db.ReminderJobs.SingleAsync(x=>x.Id==demoClaim.Value.Id)).State=="Cancelled","Cancelled demo suppressed even before outbox expansion");
db.ChangeTracker.Clear();
var revoked=await db.LinkCompanyUsers.SingleAsync(x=>x.Id==membership.Id);revoked.IsDeleted=true;await db.SaveChangesAsync();db.ChangeTracker.Clear();
var currentJob=await db.ReminderJobs.AsNoTracking().SingleAsync(x=>x.SourceKind=="Sales"&&x.State=="Pending"&&x.Purpose=="Due");
Check(!await Engine(db).Eligible(currentJob,default),"Removed staff fail delivery eligibility");
var payment=new ReminderJob{CompanyId=tenant.Id,LeadId=lead.Id,SourceKind="Payment",SourceId=Guid.NewGuid(),Purpose="Payment",RecipientId=owner.Id,DueAt=clock.Utc.UtcDateTime};
db.Add(payment);var closed=await db.Leads.SingleAsync(x=>x.Id==lead.Id);closed.Status="Won";closed.NextFollowUpDate=null;await db.SaveChangesAsync();db.ChangeTracker.Clear();
while(await Engine(db).ExpandOne(default)){}
Check((await db.ReminderJobs.SingleAsync(x=>x.Id==payment.Id)).State=="Pending","Sales closure never cancels payment-purpose work");
Check(!await Engine(db).Eligible(currentJob,default),"Closed sales source ineligible");
db.ChangeTracker.Clear();
var escalationLead=new Lead{CompanyId=tenant.Id,LeadName="QA overdue escalation",AssignedToUserId=owner.Id,NextFollowUpDate=clock.Utc.UtcDateTime.AddDays(-2)};
db.Add(escalationLead);
var ownerSub=new BrowserPushSubscription{CompanyId=tenant.Id,UserId=owner.Id,SecurityVersion=owner.SecurityVersion,EndpointHash="QA_OWNER",ProtectedJson=sub.ProtectedJson};
db.Add(ownerSub);await db.SaveChangesAsync();db.ChangeTracker.Clear();
while(await Engine(db).ExpandOne(default)){}
for(var i=0;i<5;i++){var c=await Engine(db).Claim(default);if(!c.HasValue)break;await Engine(db).Deliver(c.Value.Id,c.Value.Lease,default);}
Check(await db.ReminderJobs.CountAsync(x=>x.SourceId==escalationLead.Id&&x.State=="Delivered")==2,"Due and delayed owner escalation delivered independently");
db.ChangeTracker.Clear();
await Manager(db).Disable(tenant.Id,owner.Id,default);db.ChangeTracker.Clear();
while(await Engine(db).SendOne(default)){}
Check(await db.ReminderPushAttempts.CountAsync(x=>x.SubscriptionId==ownerSub.Id&&x.State=="Cancelled")==2,"Push opt-out cancels pending sends without deleting in-app history");
Check(await db.ReminderJobs.CountAsync(x=>x.SourceId==escalationLead.Id&&x.State=="Delivered")==2,"Opt-out leaves visible in-app tasks");
db.ChangeTracker.Clear();
var enable=await db.BrowserPushSubscriptions.SingleAsync(x=>x.Id==ownerSub.Id);enable.Active=true;await db.SaveChangesAsync();
var retryJob=await db.ReminderJobs.AsNoTracking().SingleAsync(x=>x.SourceId==escalationLead.Id&&x.Purpose=="Due");
await Manager(db).Act(tenant.Id,owner.Id,retryJob.Id,"snooze",new(retryJob.Version,clock.Utc.AddMinutes(1)),default);db.ChangeTracker.Clear();
clock.Utc=clock.Utc.AddMinutes(2);
var retryClaim=await Engine(db).Claim(default);await Engine(db).Deliver(retryClaim!.Value.Id,retryClaim.Value.Lease,default);
push.NextState="Retry";var beforeSend=push.Sends;
for(var i=0;i<4;i++){await Engine(db).SendOne(default);clock.Utc=clock.Utc.AddMinutes(10);}
Check(push.Sends-beforeSend==3 && await db.ReminderPushAttempts.AnyAsync(x=>x.JobId==retryJob.Id&&x.Generation==2&&x.State=="Failed"),"Definitively rejected pushes use bounded three-attempt retries");
push.NextState="Accepted";db.ChangeTracker.Clear();
var versioned=await db.AppUsers.SingleAsync(x=>x.Id==owner.Id);versioned.SecurityVersion++;await db.SaveChangesAsync();db.ChangeTracker.Clear();
var securityAttempt=await db.ReminderPushAttempts.AsNoTracking().FirstAsync(x=>x.SubscriptionId==ownerSub.Id);
Check(!await Engine(db).PushEligible(securityAttempt,default),"Session/security revocation invalidates browser subscriptions");
var staleJob=await db.ReminderJobs.AsNoTracking().SingleAsync(x=>x.SourceId==escalationLead.Id&&x.Purpose=="Escalation");
try{await Manager(db).Act(tenant.Id,owner.Id,staleJob.Id,"snooze",new(staleJob.Version-1,clock.Utc.AddMinutes(5)),default);throw new Exception("Stale overwrite");}catch(WorkspaceException ex)when(ex.Status==409){Check(true,"Stale notification write rejected");}
Check(JsonSerializer.Serialize(await Manager(db).List(tenant.Id,owner.Id,1,default)).Contains("QA overdue escalation"),"In-app history survives push failure");
Console.WriteLine($"PASS {checks} Feature08 checks. Test transport only; live push NOT tested. Application database untouched.");
if(args.Contains("--serve")){
 db.ChangeTracker.Clear();
 var uiLead=new Lead{CompanyId=tenant.Id,LeadName="QA reminder — long student name for responsive card verification",AssignedToUserId=owner.Id,NextFollowUpDate=clock.Utc.UtcDateTime.AddMinutes(-1)};
 db.Add(uiLead);await db.SaveChangesAsync();db.ChangeTracker.Clear();
 while(await Engine(db).ExpandOne(default)){}
 var uiClaim=await Engine(db).Claim(default);if(uiClaim.HasValue)await Engine(db).Deliver(uiClaim.Value.Id,uiClaim.Value.Lease,default);
 push.Configured=false;
 var b=WebApplication.CreateBuilder();b.WebHost.UseUrls("http://127.0.0.1:0");b.Logging.ClearProviders();
 b.Services.AddDbContext<AppDbContext>(o=>o.UseNpgsql(cs.ConnectionString));
 b.Services.AddSingleton<IConfiguration>(config);b.Services.AddSingleton<TimeProvider>(clock);b.Services.AddSingleton<IDataProtectionProvider>(protection);b.Services.AddSingleton<IPushTransport>(push);
 b.Services.AddScoped<ICompanyAccessService,CompanyAccessService>();b.Services.AddScoped<ReminderEngine>();b.Services.AddScoped<ReminderManager>();b.Services.AddSingleton<ReminderWorkerHealth>();
 b.Services.AddAccountRateLimits();b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions,QaAuth>("QA",_=>{});b.Services.AddAuthorization();
 await using var app=b.Build();app.UseAuthentication();app.UseAuthorization();app.UseRateLimiter();app.MapReminderEndpoints();
 app.MapGet("/assets/js/runtime-config.js",(HttpRequest req)=>Results.Text("window.FollowUpRuntime="+JsonSerializer.Serialize(new{environment="development",apiBaseUrl="http://"+req.Host})+";","application/javascript"));
 var session=JsonSerializer.Serialize(new{access_token=owner.Id.ToString(),expires_on=DateTime.UtcNow.AddHours(2),user=new{user_id=owner.Id,name="QA owner"},companies=new[]{new{company_id=tenant.Id,company_name="Isolated reminders QA",role="Owner"}},active_company_id=tenant.Id});
 app.MapGet("/qa",()=>Results.Content("<!doctype html><title>Feature08 isolated QA</title><h1>Isolated reminder testing</h1><p>Test authentication and test data only. Real push disabled.</p><button id='enter'>Open test workspace</button><script>document.getElementById('enter').onclick=()=>{sessionStorage.setItem('followup.auth.session',"+JsonSerializer.Serialize(session)+");location.href='/index.html#/notifications';};</script>","text/html"));
 app.UseStaticFiles(new StaticFileOptions{FileProvider=new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www"))});
 await app.StartAsync();var url=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
 using var http=new HttpClient{BaseAddress=new Uri(url)};http.DefaultRequestHeaders.Authorization=new("Bearer",owner.Id.ToString());
 Check((await http.GetAsync($"/api/companies/{tenant.Id}/notifications/?page=1")).IsSuccessStatusCode,"Notification HTTP list renders EF projection");
 Console.WriteLine("Isolated Feature08 UI: "+url+"/qa");await app.WaitForShutdownAsync();
}

sealed class TestClock:TimeProvider {public DateTimeOffset Utc=new(2026,12,7,5,0,0,TimeSpan.Zero);public override DateTimeOffset GetUtcNow()=>Utc;}
sealed class TestPush:IPushTransport {
 public int Sends;public string NextState="Accepted";public bool Configured=true;public bool Ready=>Configured;public string PublicKey=>"";public string SetupMessage=>"Explicit local TEST transport — no network delivery";
 public Task<PushResult> Send(BrowserSubscription subscription,string receipt,CancellationToken ct){Sends++;return Task.FromResult(new PushResult(NextState,"TEST provider result, no real send"));}
}
sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder){
 protected override Task<AuthenticateResult> HandleAuthenticateAsync(){
  if(!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ",""),out var actor))return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
  return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,actor.ToString())],"QA")),"QA")));
 }
}
