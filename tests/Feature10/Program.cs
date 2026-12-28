using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using FollowUpApi.Features.Reminders;
using Microsoft.AspNetCore.DataProtection;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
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
var tenant=new Company{CompanyName="Finance QA"};var other=new Company{CompanyName="Other tenant"};
var owner=new AppUser{Name="QA Owner",Email="finance-owner@example.invalid",Mobile="9991000001"};
var staff=new AppUser{Name="QA Counsellor",Email="finance-staff@example.invalid",Mobile="9991000002"};
var config=new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddInMemoryCollection(new Dictionary<string,string?>{
 [$"Payments:Merchants:{tenant.Id}:AccountId"]="acc_QA",[$"Payments:Merchants:{tenant.Id}:KeyId"]="rzp_test_QA",[$"Payments:Merchants:{tenant.Id}:KeySecret"]="EXPLICIT_TEST_SECRET",[$"Payments:Merchants:{tenant.Id}:WebhookSecret"]="EXPLICIT_LOCAL_WEBHOOK_SECRET",[$"Payments:Merchants:{tenant.Id}:Mode"]="test"
}).Build();
var settings=new MerchantSettings(config);var mock=new TestProvider();
Check(!MerchantSettings.Verify(Encoding.UTF8.GetBytes("{}"),"bad","secret"),"Bad signature rejected in constant-time verifier");
var cs=new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if(cs.Host is not ("localhost" or "127.0.0.1" or "::1"))throw new Exception("Local isolated database only");
cs.Database="postgres";var name="followup_feature10_qa_"+DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using(var c=new NpgsqlConnection(cs.ConnectionString)){await c.OpenAsync();await using var command=new NpgsqlCommand("CREATE DATABASE \""+name+"\"",c);await command.ExecuteNonQueryAsync();}
cs.Database=name;Console.WriteLine("Retained isolated QA database: "+name);
var options=new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db=new AppDbContext(options);await db.Database.MigrateAsync();await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(),"Additive migration and rerun succeeded");
FinanceManager Manager(AppDbContext d)=>new(d,new CompanyAccessService(d),config,settings);
PaymentProcessor Processor(AppDbContext d)=>new(d,Manager(d),settings,mock);
async Task Denied(Func<Task> action,int status,string label){try{await action();throw new Exception(label);}catch(WorkspaceException ex)when(ex.Status==status){Check(true,label);}finally{db.ChangeTracker.Clear();}}
var applicant=new Applicant{CompanyId=tenant.Id};
var course=new Course{CompanyId=tenant.Id,CourseName="Maths"};
var intake=new CourseIntake{CompanyId=tenant.Id,CourseId=course.Id,Name="Winter",StartsOn=new DateOnly(2026,12,1)};
var lead=new Lead{CompanyId=tenant.Id,ApplicantId=applicant.Id,CourseId=course.Id,IntakeId=intake.Id,LeadName="QA student",AssignedToUserId=staff.Id};
var admission=new Admission{CompanyId=tenant.Id,LeadId=lead.Id,ApplicantId=applicant.Id,CourseId=course.Id,IntakeId=intake.Id,AgreedFeePaise=2000000};
db.AddRange(tenant,other,owner,staff,applicant,course,intake,lead,admission,new LinkCompanyUser{CompanyId=tenant.Id,UserId=owner.Id,Role="Owner"},new LinkCompanyUser{CompanyId=tenant.Id,UserId=staff.Id,Role="Counsellor"});await db.SaveChangesAsync();
await Denied(async()=>{await Manager(db).Plan(tenant.Id,staff.Id,lead.Id,new(0,100000,null),default);},403,"Counsellor cannot record fee commitments");
await Denied(async()=>{await Manager(db).View(other.Id,owner.Id,lead.Id,default);},403,"Cross-tenant ledger denied");
await Manager(db).Plan(tenant.Id,owner.Id,lead.Id,new(0,100000,DateTimeOffset.UtcNow.AddDays(2)),default);db.ChangeTracker.Clear();
var account=await db.FeeAccounts.AsNoTracking().SingleAsync();
Check(account.AgreedPaise==2000000 && (await db.Admissions.SingleAsync()).State=="Pending","Pending admission creates frozen fee commitment without confirmation");db.ChangeTracker.Clear();
var manual=new ManualFee(Guid.NewGuid(),account.Version,"Receipt",100000,null,"Cash","QA-001","Token received manually",DateTimeOffset.UtcNow);
await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,manual,default);db.ChangeTracker.Clear();
await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,manual,default);db.ChangeTracker.Clear();
Check(await db.FeeEntries.CountAsync()==1,"Manual retry creates one receipt");
await Denied(async()=>{await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,manual with{AmountPaise=200000},default);},409,"Conflicting idempotency key rejected");
await Denied(async()=>{await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,manual with{RequestKey=Guid.NewGuid()},default);},409,"Stale manual ledger update rejected");
account=await db.FeeAccounts.AsNoTracking().SingleAsync();var receipt=await db.FeeEntries.AsNoTracking().SingleAsync();
await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,new(Guid.NewGuid(),account.Version,"Refund",50000,receipt.Id,"Cash","QA-R1","Partial cash refund",DateTimeOffset.UtcNow),default);db.ChangeTracker.Clear();
account=await db.FeeAccounts.AsNoTracking().SingleAsync();
var totals=FinanceManager.Totals(account,await db.FeeEntries.ToListAsync());
Check(totals.Net==50000 && totals.Outstanding==1950000 && totals.DepositReceived==50000,"Manual partial refund preserves gross/net/deposit and balance");db.ChangeTracker.Clear();
await Denied(async()=>{await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,new(Guid.NewGuid(),account.Version,"Refund",60000,receipt.Id,"Cash","QA-R2","Too much",DateTimeOffset.UtcNow),default);},400,"Over-refund rejected");
await Manager(db).Link(tenant.Id,owner.Id,lead.Id,new(Guid.NewGuid(),account.Version,2000000),default);db.ChangeTracker.Clear();
await Processor(db).LinkOne(default);
var link=await db.FeeLinks.AsNoTracking().SingleAsync();
Check(link.State=="Ready" && mock.Creates==1,"Durable link queued then dispatched outside business transaction");
Check(link.OrderId == "" && link.Url == "https://rzp.io/i/QA", "F05 fresh CREATE without order_id yields usable verified link, not a receipt");
mock.Payments["pay_one"]=100000;mock.Payments["pay_two"]=200000;mock.Payments["pay_refund_first"]=150000;
byte[] Event(string kind,string payment,string? refund=null,long? amount=null,string currency="INR")=>JsonSerializer.SerializeToUtf8Bytes(new{account_id="acc_QA",@event=kind,payload=new{payment=new{entity=new{id=payment,amount=amount??mock.Payments.GetValueOrDefault(payment),currency,order_id="order_QA"}},refund=new{entity=new{id=refund,payment_id=payment}},payment_link=new{entity=new{id="plink_QA"}}}});
async Task Receive(byte[] bytes,string id){var signature=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.Get(tenant.Id).WebhookSecret),bytes));await using var d=new AppDbContext(options);await Processor(d).Receive(bytes,signature,id,default);}
await Denied(()=>Processor(db).Receive(Event("payment.captured","pay_one"),"bad","bad",default),401,"Raw-body bad signature rejected before persistence");
var one=Event("payment_link.partially_paid","pay_one");await Task.WhenAll(Receive(one,"evt_one"),Receive(one,"evt_one"));
Check(await db.PaymentInbox.CountAsync()==1,"Concurrent webhook event replay deduplicated");
await Processor(db).InboxOne(default);await Receive(one,"evt_one_different");await Processor(db).InboxOne(default);
Check(await db.FeeEntries.CountAsync(x=>x.Reference=="pay_one")==1,"Different events for same account/payment create one receipt");
await Receive(Event("payment_link.partially_paid","pay_two"),"evt_two");await Processor(db).InboxOne(default);
account=await db.FeeAccounts.AsNoTracking().SingleAsync();
totals=FinanceManager.Totals(account,await db.FeeEntries.Where(x=>x.Evidence=="Razorpay test").ToListAsync());
Check(totals.Gross==300000 && totals.Outstanding==1700000,"Two partial payments count INR 3000, not INR 20000 link face value");db.ChangeTracker.Clear();
await Receive(Event("refund.processed","pay_refund_first","rfnd_QA"),"evt_refund_first");await Processor(db).InboxOne(default);
await Receive(Event("payment.captured","pay_refund_first"),"evt_after_refund");await Processor(db).InboxOne(default);
await Receive(Event("refund.processed","pay_refund_first","rfnd_QA"),"evt_refund_repeat");await Processor(db).InboxOne(default);
Check(await db.FeeEntries.CountAsync(x=>x.Reference=="pay_refund_first")==1 && await db.FeeEntries.CountAsync(x=>x.Reference=="rfnd_QA")==1,"Refund-before-payment atomically resolves once; later events do not duplicate");
mock.Payments["pay_authorized"]=100000;mock.Authorized=true;
await Receive(Event("payment.captured","pay_authorized"),"evt_authorized");await Processor(db).InboxOne(default);mock.Authorized=false;
Check(!await db.FeeEntries.AnyAsync(x=>x.Reference=="pay_authorized"),"Authorized payment never becomes captured collection");
await Receive(Event("payment.captured","pay_two",amount:99999),"evt_wrong_amount");await Processor(db).InboxOne(default);
Check((await db.PaymentInbox.SingleAsync(x=>x.EventId=="evt_wrong_amount")).State=="Rejected","Wrong callback amount rejected");db.ChangeTracker.Clear();
await Receive(Event("payment.captured","pay_two",currency:"USD"),"evt_wrong_currency");await Processor(db).InboxOne(default);
Check((await db.PaymentInbox.SingleAsync(x=>x.EventId=="evt_wrong_currency")).State=="Rejected","Wrong callback currency rejected");db.ChangeTracker.Clear();
var view=JsonSerializer.SerializeToElement(await Manager(db).View(tenant.Id,owner.Id,lead.Id,default));
Check(view.GetProperty("totals").GetProperty("Net").GetInt64()==50000,"Sandbox collections never inflate real net collections");
Check((await db.Admissions.SingleAsync()).State=="Pending","Token payments do not confirm admission");db.ChangeTracker.Clear();
var changed=await db.Leads.SingleAsync();changed.AssignedToUserId=owner.Id;await db.SaveChangesAsync();db.ChangeTracker.Clear();
await Denied(async()=>{await Manager(db).View(tenant.Id,staff.Id,lead.Id,default);},404,"Assigned-only counsellor cannot see other enquiry finance");
// Crash after create acceptance: existing reference can recover but must never create again.
var unknown=await db.FeeLinks.SingleAsync();unknown.ProviderId="";unknown.OrderId="";unknown.State="Unknown";unknown.NextAttempt=DateTime.UtcNow;await db.SaveChangesAsync();db.ChangeTracker.Clear();
await Processor(db).LinkOne(default);
Check(mock.Creates==1 && (await db.FeeLinks.SingleAsync()).ProviderId=="plink_QA","Unknown link creation reconciles by reference without blind resend");
db.ChangeTracker.Clear();
await Denied(()=>Processor(db).Receive(Encoding.UTF8.GetBytes("{\"account_id\":\"acc_other\"}"),"00","evt_foreign",default),401,"Unconfigured merchant account rejected");
var tampered=Event("payment.captured","pay_one");tampered=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(tampered).Replace("order_QA","order_wrong"));
await Receive(tampered,"evt_wrong_order");await Processor(db).InboxOne(default);
Check((await db.PaymentInbox.AsNoTracking().SingleAsync(x=>x.EventId=="evt_wrong_order")).State=="Rejected","Callback wrong order rejected");
mock.Payments["pay_excess"]=2000000;
await Receive(Event("payment.captured","pay_excess"),"evt_excess");await Processor(db).InboxOne(default);
Check(!await db.FeeEntries.AnyAsync(x=>x.Reference=="pay_excess"),"Aggregate captured amount cannot exceed original link/order amount");
var signBody=Event("payment.captured","pay_one");var sign=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(settings.Get(tenant.Id).WebhookSecret),signBody));
Check(!MerchantSettings.Verify(signBody.Concat(new byte[]{32}).ToArray(),sign,settings.Get(tenant.Id).WebhookSecret),"Raw-body whitespace mutation invalidates signature");

db.ChangeTracker.Clear();
mock.Payments["pay_race"]=10000;
await Receive(Event("payment.captured","pay_race"),"evt_race_a");await Receive(Event("payment_link.partially_paid","pay_race"),"evt_race_b");
async Task Process(){await using var d=new AppDbContext(options);await Processor(d).InboxOne(default);}
await Task.WhenAll(Process(),Process());
Check(await db.FeeEntries.CountAsync(x=>x.Reference=="pay_race")==1,"Simultaneous workers post one receipt for different events of same payment");
await Denied(async()=>{await new FollowUpApi.Features.Education.EducationManager(db,new CompanyAccessService(db),config).SaveAdmission(tenant.Id,owner.Id,lead.Id,new(Guid.NewGuid(),applicant.Id,intake.Id,3000000,false,null,1),default);},409,"Legacy admission editor cannot rewrite an existing ledger commitment");
account=await db.FeeAccounts.AsNoTracking().SingleAsync();
await Manager(db).Reminder(tenant.Id,owner.Id,lead.Id,account.Version,default);db.ChangeTracker.Clear();
await Manager(db).Reminder(tenant.Id,owner.Id,lead.Id,account.Version,default);db.ChangeTracker.Clear();
var feeJob=await db.ReminderJobs.AsNoTracking().SingleAsync(x=>x.SourceKind=="Payment");
Check(await db.ReminderJobs.CountAsync(x=>x.SourceKind=="Payment")==1,"Duplicate reminder request creates one internal task");
var closed=await db.Leads.SingleAsync();closed.Status="Won";await db.SaveChangesAsync();db.ChangeTracker.Clear();
ReminderEngine Engine()=>new(db,new CompanyAccessService(db),config,TimeProvider.System,new EphemeralDataProtectionProvider(),new NoPush());
Check(await Engine().Eligible(feeJob,default),"Sales closure preserves legitimate outstanding fee reminder");
var settle=new ManualFee(Guid.NewGuid(),account.Version,"Receipt",1950000,null,"Bank","QA-SETTLE","Isolated full fee settlement",DateTimeOffset.UtcNow);
await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,settle,default);db.ChangeTracker.Clear();
Check(!await Engine().Eligible(feeJob,default),"Fully collected real fee suppresses obsolete payment reminder");
var settled=await db.FeeEntries.AsNoTracking().SingleAsync(x=>x.Reference=="QA-SETTLE");account=await db.FeeAccounts.AsNoTracking().SingleAsync();
await Manager(db).Manual(tenant.Id,owner.Id,lead.Id,new(Guid.NewGuid(),account.Version,"Refund",1950000,settled.Id,"Bank","QA-UNDO","Isolated refund preserves correction history",DateTimeOffset.UtcNow),default);db.ChangeTracker.Clear();
Check(await Engine().Eligible(feeJob,default),"Refund restores outstanding fee eligibility without inventing sales follow-up");
var workspace=JsonSerializer.SerializeToElement(await Manager(db).Workspace(tenant.Id,owner.Id,"QA student","outstanding",1,default));
Check(workspace.GetProperty("total").GetInt32()==1 && workspace.GetProperty("items")[0].GetProperty("outstanding").GetInt64()==1950000,"Payments workspace reconciles real net collections and excludes sandbox receipts");
await Denied(async()=>{await Manager(db).Workspace(other.Id,owner.Id,null,"all",1,default);},403,"Payments workspace rejects foreign tenant");
await Denied(async()=>{await Manager(db).Workspace(tenant.Id,owner.Id,null,"all",0,default);},400,"Payments workspace validates pagination");
var hidden=JsonSerializer.SerializeToElement(await Manager(db).Workspace(tenant.Id,staff.Id,null,"all",1,default));
Check(hidden.GetProperty("total").GetInt32()==0,"Payments workspace hides reassigned enquiries from counsellor");
var empty=JsonSerializer.SerializeToElement(await Manager(db).Workspace(tenant.Id,owner.Id,"no match","all",1,default));
Check(empty.GetProperty("total").GetInt32()==0,"Payments workspace filtered empty state uses real data");
var livePrefix = $"Payments:Merchants:{tenant.Id}";
foreach (var field in new[] { "AccountId", "KeyId", "KeySecret", "WebhookSecret" }) config[livePrefix + ":Modes:test:" + field] = config[livePrefix + ":" + field];
config[livePrefix + ":Modes:live:AccountId"]="acc_QA";
config[livePrefix + ":Modes:live:KeyId"]="rzp_live_QA";
config[livePrefix + ":Modes:live:KeySecret"]="EXPLICIT_LIVE_FIXTURE_NOT_REAL";
config[livePrefix + ":Modes:live:WebhookSecret"]="EXPLICIT_LIVE_FIXTURE_WEBHOOK";
config[livePrefix + ":Mode"]="live";
await Denied(()=>Task.Run(()=>settings.Get(tenant.Id)),409,"Live activation remains blocked without evidence gates");
config[livePrefix + ":LiveEnabled"]="true"; config[livePrefix + ":SandboxVerified"]="true"; config[livePrefix + ":LiveWebhookVerified"]="true"; config[livePrefix + ":VerificationReference"]="ISOLATED FIXTURE ONLY";
Check(settings.Get(tenant.Id).Mode=="live" && settings.Get(tenant.Id,"test",false).Mode=="test","Explicit activation preserves historical test credential routing");
var signedBody=Encoding.UTF8.GetBytes("{\"account_id\":\"acc_QA\"}");
var liveSignature=Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes("EXPLICIT_LIVE_FIXTURE_WEBHOOK"),signedBody));
Check(settings.Resolve("acc_QA",signedBody,liveSignature).Mode=="live","Webhook mode selected by distinct verified secret, not client mode");
var oldReceipt=await db.FeeEntries.AsNoTracking().FirstAsync(x=>x.Mode=="test");
try { await db.FeeEntries.Where(x=>x.Id==oldReceipt.Id).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.Mode,"live")); throw new Exception("Mode relabel accepted"); }
catch(PostgresException ex) when(ex.SqlState=="P0001") { Check(true,"Database rejects relabelling a test receipt as live"); }
var priorReal = FinanceManager.Totals(account,await db.FeeEntries.AsNoTracking().Where(x=>x.Mode!="test").ToListAsync()).Net;
db.Add(new FeeEntry{CompanyId=tenant.Id,FeeAccountId=account.Id,Mode="live",Merchant="acc_QA",Evidence="Razorpay live",Kind="Receipt",AmountPaise=12345,UniqueKey="isolated-live-mode-arithmetic",OccurredAt=DateTime.UtcNow});await db.SaveChangesAsync();db.ChangeTracker.Clear();
Check(FinanceManager.Totals(account,await db.FeeEntries.AsNoTracking().Where(x=>x.Mode!="test").ToListAsync()).Net==priorReal+12345,"Manual plus live-mode fixture collections exclude all test money");
config[livePrefix + ":Mode"]="test";
config["urls"]="http://127.0.0.1:0";
var b=WebApplication.CreateBuilder();b.Logging.ClearProviders();b.Services.AddSingleton<IConfiguration>(config);
b.Services.AddDbContext<AppDbContext>(o=>o.UseNpgsql(cs.ConnectionString));b.Services.AddScoped<ICompanyAccessService,CompanyAccessService>();b.Services.AddSingleton(settings);b.Services.AddSingleton<IRazorpayAdapter>(mock);b.Services.AddScoped<FinanceManager>();b.Services.AddScoped<PaymentProcessor>();
b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions,QaAuth>("QA",_=>{});b.Services.AddAuthorization();
await using var app=b.Build();
app.Use(async(context,next)=>{context.Response.OnStarting(()=>{if(context.Request.Path=="/qa")context.Response.ContentType="text/html; charset=utf-8";return Task.CompletedTask;});await next();});
app.UseAuthentication();app.UseAuthorization();app.MapFinanceEndpoints();
app.MapGet("/assets/js/runtime-config.js",(HttpRequest req)=>Results.Text("window.FollowUpRuntime="+JsonSerializer.Serialize(new{environment="development",apiBaseUrl="http://"+req.Host})+";","application/javascript"));
var session=JsonSerializer.Serialize(new{access_token=owner.Id.ToString(),expires_on=DateTime.UtcNow.AddHours(2),user=new{user_id=owner.Id,name="QA owner"},companies=new[]{new{company_id=tenant.Id,company_name="Isolated finance QA",role="Owner"}},active_company_id=tenant.Id});
var scripts=new[]{"vendor/jquery/jquery.min.js","assets/js/runtime-config.js","assets/js/config.js","assets/js/core/html.js","assets/js/core/storage.js","assets/js/core/api-client.js","assets/js/core/router.js","assets/js/components/toast.js","assets/js/components/ui.js","assets/js/features/leads/finance.js"};
app.MapGet("/qa",()=>Results.Content("<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>Finance QA — isolated test data</title><link rel='stylesheet' href='/assets/css/tokens.css'><link rel='stylesheet' href='/assets/css/app.css'></head><body><main class='panel panel-body' style='max-width:1100px;margin:16px auto'><h1>Admission payments · isolated QA</h1><p>Local test transport. No real payment provider calls.</p><div id='finance-qa'></div></main><div id='toast-root'></div><script>sessionStorage.setItem('followup.auth.session',"+JsonSerializer.Serialize(session)+");</script>"+string.Concat(scripts.Select(s=>"<script src='/"+s+"'></script>"))+"<script>FollowUp.finance.detail($('#finance-qa'),FollowUp.storage.getCompany(),'"+lead.Id+"');</script></body></html>","text/html"));
app.UseStaticFiles(new StaticFileOptions{FileProvider=new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www"))});await app.StartAsync();
var url=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();using var http=new HttpClient{BaseAddress=new Uri(url)};
Check((int)(await http.GetAsync($"/api/companies/{tenant.Id}/finance/enquiries/{lead.Id}")).StatusCode==401,"Anonymous HTTP ledger access rejected");
http.DefaultRequestHeaders.Authorization=new("Bearer",owner.Id.ToString());
Check((await http.GetAsync($"/api/companies/{tenant.Id}/finance/enquiries/{lead.Id}")).IsSuccessStatusCode,"Actual HTTP finance view executes ledger projection");
Check((await http.GetAsync($"/api/companies/{tenant.Id}/finance/health")).IsSuccessStatusCode,"Owner HTTP setup and reconciliation health available");
Console.WriteLine($"PASS {checks} Feature10 checks. Explicit in-memory provider responses only; no Razorpay network call or real money. Main database untouched.");
if(args.Contains("--serve")){Console.WriteLine("Isolated Feature10 UI: "+url+"/qa");await app.WaitForShutdownAsync();}

sealed class TestProvider : IRazorpayAdapter
{
 public int Creates;public bool Authorized;public Dictionary<string,long> Payments=new();private FeeLink? link;
 private static JsonElement Json(object o)=>JsonSerializer.SerializeToElement(o);
 private JsonElement Link()=>Json(new{id="plink_QA",order_id="order_QA",reference_id=link!.Id.ToString("N"),amount=link.AmountPaise,currency="INR",short_url="https://rzp.io/i/QA",status="created",payments=Array.Empty<object>()});
 public Task<JsonElement>Create(Merchant m,FeeLink l,CancellationToken ct){Creates++;link=l;return Task.FromResult(Json(new{id="plink_QA",reference_id=l.Id.ToString("N"),amount=l.AmountPaise,currency="INR",short_url="https://rzp.io/i/QA",status="created",payments=(object?)null}));}
 public Task<JsonElement?>Find(Merchant m,string reference,CancellationToken ct)=>Task.FromResult<JsonElement?>(Link());
 public Task<JsonElement>Get(Merchant m,string kind,string id,CancellationToken ct)=>Task.FromResult(kind switch{
  "payment_links"=>Link(),
  "orders"=>Json(new{id="order_QA",amount=link!.AmountPaise,currency="INR"}),
  "payments"=>Json(new{id,amount=Payments[id],currency="INR",order_id="order_QA",status=Authorized?"authorized":"captured",method="upi",created_at=DateTimeOffset.UtcNow.ToUnixTimeSeconds()}),
  "refunds"=>Json(new{id,payment_id="pay_refund_first",amount=50000,status="processed",created_at=DateTimeOffset.UtcNow.ToUnixTimeSeconds()}),
  _=>throw new Exception("Unexpected test provider operation")});
}
sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options,ILoggerFactory logger,UrlEncoder encoder):AuthenticationHandler<AuthenticationSchemeOptions>(options,logger,encoder)
{
 protected override Task<AuthenticateResult> HandleAuthenticateAsync(){
  if(!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ",""),out var actor))return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
  return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier,actor.ToString())],"QA")),"QA")));
 }
}
sealed class NoPush:IPushTransport
{
 public bool Ready=>false;public string PublicKey=>"";public string SetupMessage=>"Local tests: push disabled";
 public Task<PushResult> Send(BrowserSubscription subscription,string receipt,CancellationToken ct)=>throw new Exception("No push sends authorized by finance tests");
}
