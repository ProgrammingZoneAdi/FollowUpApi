using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.WhatsApp;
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
connection.Database = "postgres"; var name = "followup_feature11_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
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
await Denied(async () => { await Manager(db).Setup(tenant.Id, staff.Id, setup, default); }, 403, "Counsellor cannot configure credentials");
await Manager(db).Setup(tenant.Id, owner.Id, setup, default); db.ChangeTracker.Clear();
var a = await db.WhatsAppAccounts.AsNoTracking().SingleAsync();
Check(!a.ProtectedCredentials.Contains(setup.Token) && secrets.Read(a).Token == setup.Token, "Credentials encrypted and tenant-purpose decryptable");
try { secrets.Read(new WhatsAppAccount { CompanyId = other.Id, ProtectedCredentials = a.ProtectedCredentials }); throw new Exception("Cross-tenant decrypt"); } catch (CryptographicException) { Check(true, "Tenant-bound credential encryption"); }
await Manager(db).Sync(tenant.Id, owner.Id, default); db.ChangeTracker.Clear();
byte[] Envelope(object value, string waba = "1234567890") => JsonSerializer.SerializeToUtf8Bytes(new { @object = "whatsapp_business_account", entry = new[] { new { id = waba, changes = new[] { new { field = "messages", value } } } } });
byte[] Incoming(string id, string text) => Envelope(new { metadata = new { phone_number_id = "2234567890" }, messages = new[] { new { id, from = phone, type = "text", timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), text = new { body = text } } } });
string Sign(byte[] bytes) => "sha256=" + Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(setup.AppSecret), bytes));
var inbound = Incoming("wamid.QA1", "Hello, I have questions about my two children.");
await Denied(() => Processor(db).Receive(inbound, "sha256=00", default), 401, "Invalid webhook signature rejected");
await Processor(db).Receive(inbound, Sign(inbound), default); db.ChangeTracker.Clear(); await Processor(db).Receive(inbound, Sign(inbound), default); db.ChangeTracker.Clear();
Check(await db.WhatsAppMessages.CountAsync() == 1, "Replayed inbound creates one message");
var conversation = await db.WhatsAppConversations.AsNoTracking().SingleAsync(); var incoming = await db.WhatsAppMessages.AsNoTracking().SingleAsync();
await Denied(async () => { await Manager(db).Thread(tenant.Id, staff.Id, conversation.Id, 1, default); }, 404, "Sibling counsellor cannot open unshared guardian thread");
await Denied(async () => { await Manager(db).Thread(other.Id, owner.Id, conversation.Id, 1, default); }, 403, "Cross-tenant thread denied");
await Manager(db).Share(tenant.Id, owner.Id, incoming.Id, new(incoming.Version, lead1.Id, "Owner reviewed this specific text for sibling one"), default); db.ChangeTracker.Clear();
var view = JsonSerializer.SerializeToElement(await Manager(db).Thread(tenant.Id, staff.Id, conversation.Id, 1, default));
Check(view.GetProperty("rows").GetArrayLength() == 1 && view.GetProperty("leads").GetArrayLength() == 1, "Explicit message context only, sibling enquiry hidden");
await Denied(async () => { await Manager(db).Thread(tenant.Id, staff2.Id, conversation.Id, 1, default); }, 404, "Other sibling counsellor still cannot open thread");
await Denied(async () => { await Manager(db).Share(tenant.Id, staff.Id, incoming.Id, new(2, lead2.Id, "Tampered sharing"), default); }, 403, "Counsellor cannot expand message permissions");
var draft = new MessageDraft(Guid.NewGuid(), lead1.Id, "Hello from the institute", "Service", "", "");
await Denied(async () => { await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft, default); }, 409, "No sends without recorded consent");
conversation = await db.WhatsAppConversations.AsNoTracking().SingleAsync();
await Manager(db).Consent(tenant.Id, owner.Id, conversation.Id, new(conversation.Version, "All", true, "Isolated QA consent, not a real recipient", DateTimeOffset.UtcNow.AddSeconds(-1)), default); db.ChangeTracker.Clear();
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft, default); db.ChangeTracker.Clear();
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft, default); db.ChangeTracker.Clear();
Check(await db.WhatsAppMessages.CountAsync(x => x.Direction == "Outgoing") == 1, "Duplicate request queues exactly once");
await Denied(async () => { await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft with { Body = "Different" }, default); }, 409, "Idempotency identity cannot change content");
await Processor(db).Work(default); db.ChangeTracker.Clear();
var sent = await db.WhatsAppMessages.AsNoTracking().SingleAsync(x => x.Direction == "Outgoing");
Check(sent.State == "Accepted" && provider.Sends == 1, "Provider acceptance is not Delivered");
byte[] Status(WhatsAppMessage m, string state, string recipient = phone) => Envelope(new { metadata = new { phone_number_id = "2234567890" }, statuses = new[] { new { id = m.ProviderId.Length > 0 ? m.ProviderId : "wamid.QA_UNKNOWN", recipient_id = recipient, status = state, timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), biz_opaque_callback_data = m.Id.ToString("N") } } });
var delivered = Status(sent, "delivered"); await Processor(db).Receive(delivered, Sign(delivered), default); db.ChangeTracker.Clear(); await Processor(db).Receive(delivered, Sign(delivered), default); db.ChangeTracker.Clear();
Check((await db.WhatsAppMessages.SingleAsync(x => x.Id == sent.Id)).State == "Delivered" && await db.WhatsAppEvents.CountAsync(x => x.Kind == "Callback") == 1, "Verified delivery callback deduplicated"); db.ChangeTracker.Clear();
var older = Status(sent, "sent"); await Processor(db).Receive(older, Sign(older), default); db.ChangeTracker.Clear();
Check((await db.WhatsAppMessages.SingleAsync(x => x.Id == sent.Id)).State == "Delivered", "Out-of-order sent cannot downgrade delivery"); db.ChangeTracker.Clear();
var badRecipient = Status(sent, "read", "919993000099"); await Denied(() => Processor(db).Receive(badRecipient, Sign(badRecipient), default), 400, "Wrong callback recipient binding rejected");
var wrongTenant = Envelope(new { metadata = new { phone_number_id = "2234567890" }, messages = Array.Empty<object>() }, "9999999999");
await Denied(() => Processor(db).Receive(wrongTenant, Sign(wrongTenant), default), 401, "Wrong WABA cannot route into tenant");
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft with { RequestKey = Guid.NewGuid() }, default); db.ChangeTracker.Clear();
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft with { RequestKey = Guid.NewGuid(), LeadId = lead2.Id }, default); db.ChangeTracker.Clear();
var stop = Incoming("wamid.QA_STOP", "STOP"); await Processor(db).Receive(stop, Sign(stop), default); db.ChangeTracker.Clear();
Check(await db.WhatsAppMessages.CountAsync(x => x.State == "Suppressed") == 2, "Guardian opt-out suppresses both siblings' pending sends");
db.Add(new Lead { CompanyId = tenant.Id, ApplicantId = one.Id, ContactPointId = contact.Id, LeadName = "Return enquiry" }); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
await Denied(async () => { await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft with { RequestKey = Guid.NewGuid() }, default); }, 409, "New enquiry does not reset guardian opt-out");
conversation = await db.WhatsAppConversations.AsNoTracking().SingleAsync();
await Manager(db).Consent(tenant.Id, owner.Id, conversation.Id, new(conversation.Version, "All", true, "Explicit fresh QA renewal", DateTimeOffset.UtcNow), default); db.ChangeTracker.Clear();
await db.WhatsAppConversations.ExecuteUpdateAsync(x => x.SetProperty(c => c.LastInboundAt, DateTime.UtcNow.AddDays(-2))); db.ChangeTracker.Clear();
await Denied(async () => { await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, draft with { RequestKey = Guid.NewGuid() }, default); }, 409, "Free text blocked outside 24-hour window");
var template = draft with { RequestKey = Guid.NewGuid(), Body = "", Purpose = "Utility", Template = "admission_update", Language = "en" };
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, template, default); db.ChangeTracker.Clear(); provider.ThrowAfterAccept = true;
await Processor(db).Work(default); db.ChangeTracker.Clear(); var unknown = await db.WhatsAppMessages.AsNoTracking().SingleAsync(x => x.RequestKey == template.RequestKey);
Check(unknown.State == "Unknown", "Lost provider response remains Unknown"); var attempts = provider.Sends;
await Processor(db).Work(default); db.ChangeTracker.Clear(); Check(provider.Sends == attempts, "Unknown send not blindly repeated");
var recovered = Status(unknown, "read"); await Processor(db).Receive(recovered, Sign(recovered), default); db.ChangeTracker.Clear();
Check((await db.WhatsAppMessages.SingleAsync(x => x.Id == unknown.Id)).State == "Read", "Opaque verified callback reconciles unknown outcome"); db.ChangeTracker.Clear();
await Denied(async () => { await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, template with { RequestKey = Guid.NewGuid(), Template = "unapproved" }, default); }, 409, "Unapproved template rejected");
provider.ThrowAfterAccept = false;
var concurrent = template with { RequestKey = Guid.NewGuid() };
await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ => { await using var d = new AppDbContext(options); await Manager(d).Queue(tenant.Id, owner.Id, conversation.Id, concurrent, default); }));
Check(await db.WhatsAppMessages.CountAsync(x => x.RequestKey == concurrent.RequestKey) == 1, "Concurrent identical requests create one durable message");
var beforeWorkers = provider.Sends;
await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ => { await using var d = new AppDbContext(options); await Processor(d).Work(default); }));
Check(provider.Sends == beforeWorkers + 1, "Concurrent workers claim a message once");
var crash = template with { RequestKey = Guid.NewGuid() };
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, crash, default); db.ChangeTracker.Clear();
await db.WhatsAppMessages.Where(x => x.RequestKey == crash.RequestKey).ExecuteUpdateAsync(s => s.SetProperty(x => x.State, "Dispatching").SetProperty(x => x.LeaseUntil, DateTime.UtcNow.AddMinutes(-5)));
beforeWorkers = provider.Sends; await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == beforeWorkers && (await db.WhatsAppMessages.SingleAsync(x => x.RequestKey == crash.RequestKey)).State == "Unknown", "Restart recovers expired dispatch without a blind resend"); db.ChangeTracker.Clear();
conversation = await db.WhatsAppConversations.AsNoTracking().SingleAsync();
await Denied(async () => { await Manager(db).Consent(tenant.Id, owner.Id, conversation.Id, new(conversation.Version, "All", true, "Old evidence cannot undo STOP", DateTimeOffset.UtcNow.AddDays(-5)), default); }, 409, "Old consent evidence cannot override a later withdrawal");
await db.LinkCompanyUsers.Where(x => x.UserId == staff.Id).ExecuteUpdateAsync(x => x.SetProperty(l => l.Status, "Inactive"));
await Denied(async () => { await Manager(db).Thread(tenant.Id, staff.Id, conversation.Id, 1, default); }, 403, "Removed staff cannot retain message access");
var refreshDraft = template with { RequestKey = Guid.NewGuid() };
await Manager(db).Queue(tenant.Id, owner.Id, conversation.Id, refreshDraft, default); db.ChangeTracker.Clear();
await db.WhatsAppAccounts.ExecuteUpdateAsync(s => s.SetProperty(x => x.SyncedAt, DateTime.UtcNow.AddDays(-2)));
provider.FailSync = true; beforeWorkers = provider.Sends;
await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == beforeWorkers && (await db.WhatsAppMessages.AsNoTracking().SingleAsync(x => x.RequestKey == refreshDraft.RequestKey)).State == "Waiting", "Temporary refresh failure waits without losing queued work");
Check((await db.WhatsAppAccounts.AsNoTracking().SingleAsync()).SyncRetryAt > DateTime.UtcNow, "Refresh failure persists bounded retry backoff");
provider.FailSync = false;
await db.WhatsAppAccounts.ExecuteUpdateAsync(s => s.SetProperty(x => x.SyncRetryAt, DateTime.UtcNow.AddSeconds(-1)));
await db.WhatsAppMessages.Where(x => x.RequestKey == refreshDraft.RequestKey).ExecuteUpdateAsync(s => s.SetProperty(x => x.NotBefore, DateTime.UtcNow.AddSeconds(-1)));
await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(provider.Sends == beforeWorkers + 1 && (await db.WhatsAppMessages.AsNoTracking().SingleAsync(x => x.RequestKey == refreshDraft.RequestKey)).State == "Accepted", "Managed refresh resumes waiting work exactly once locally");
await Processor(db).Work(default); db.ChangeTracker.Clear(); Check(provider.Sends == beforeWorkers + 1, "Refresh resume does not duplicate accepted sends");
await db.WhatsAppAccounts.ExecuteUpdateAsync(s => s.SetProperty(x => x.SyncedAt, DateTime.UtcNow.AddDays(-2)));
provider.Revoked = true; await Processor(db).Work(default); db.ChangeTracker.Clear();
Check(!(await db.WhatsAppAccounts.AsNoTracking().SingleAsync()).Enabled, "Revoked provider credentials require explicit owner activation");
Console.WriteLine($"Feature11: {count} checks passed. Provider is explicit LOCAL TEST TRANSPORT. No Meta calls or real sends.");

if (args.Contains("--serve"))
{
    config["urls"] = "http://127.0.0.1:55449";
    var b = WebApplication.CreateBuilder(); b.WebHost.UseUrls("http://127.0.0.1:55449"); b.Logging.ClearProviders();
    b.Services.AddSingleton<IConfiguration>(config); b.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection.ConnectionString));
    b.Services.AddScoped<ICompanyAccessService, CompanyAccessService>(); b.Services.AddSingleton(secrets); b.Services.AddSingleton<IWhatsAppCloud>(provider);
    b.Services.AddScoped<WhatsAppManager>(); b.Services.AddScoped<WhatsAppProcessor>();
    b.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions, QaAuth>("QA", _ => { }); b.Services.AddAuthorization();
    await using var app = b.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapWhatsAppEndpoints();
    app.MapGet("/assets/js/runtime-config.js", (HttpRequest req) => Results.Text("window.FollowUpRuntime=" + JsonSerializer.Serialize(new { environment = "development", apiBaseUrl = "http://" + req.Host }) + ";", "application/javascript"));
    var session = JsonSerializer.Serialize(new { access_token = owner.Id.ToString(), expires_on = DateTime.UtcNow.AddHours(2), user = new { user_id = owner.Id, name = "Isolated QA owner", company = "Local test transport — no real sends" }, companies = new[] { new { company_id = tenant.Id, company_name = "Isolated WhatsApp QA", role = "Owner" } }, active_company_id = tenant.Id });
    var scripts = new[] { "vendor/jquery/jquery.min.js", "assets/js/runtime-config.js", "assets/js/config.js", "assets/js/core/html.js", "assets/js/core/storage.js", "assets/js/core/api-client.js", "assets/js/core/router.js", "assets/js/components/toast.js", "assets/js/components/ui.js", "assets/js/components/app-shell.js", "assets/js/features/leads/whatsapp.js" };
    app.MapGet("/qa", () => Results.Content("<!doctype html><html><head><meta name='viewport' content='width=device-width,initial-scale=1'><title>WhatsApp isolated QA</title><link rel='stylesheet' href='/assets/css/tokens.css'><link rel='stylesheet' href='/assets/css/app.css'></head><body><div id='app'></div><div id='toast-root'></div><script>sessionStorage.setItem('followup.auth.session'," + JsonSerializer.Serialize(session) + ");</script>" + string.Concat(scripts.Select(s => "<script src='/" + s + "'></script>")) + "<script>FollowUp.router.register('/whatsapp',{render:FollowUp.whatsapp.render});FollowUp.router.start();</script></body></html>", "text/html", Encoding.UTF8));
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www")) });
    await app.StartAsync(); Console.WriteLine("Isolated UI: http://127.0.0.1:55449/qa#/whatsapp"); await app.WaitForShutdownAsync();
}

sealed class TestCloud : IWhatsAppCloud
{
    public int Sends; public bool ThrowAfterAccept; public bool FailSync; public bool Revoked;
    public Task<string> Send(WhatsAppAccount a, string recipient, WhatsAppMessage m, CancellationToken ct)
    { Sends++; if (ThrowAfterAccept) throw new HttpRequestException("Simulated lost response after acceptance"); return Task.FromResult("wamid.QA_OUT" + Sends); }
    public Task<string> Sync(WhatsAppAccount a, CancellationToken ct)
    {
        if (Revoked) throw new HttpRequestException("Revoked test credential", null, System.Net.HttpStatusCode.Unauthorized);
        if (FailSync) throw new HttpRequestException("Temporary test transport failure");
        return Task.FromResult("[{\"name\":\"admission_update\",\"language\":\"en\",\"status\":\"APPROVED\",\"category\":\"UTILITY\",\"components\":[{\"type\":\"BODY\",\"text\":\"Please contact the institute about your enquiry.\"}]}]");
    }
}

sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Guid.TryParse(Request.Headers.Authorization.ToString().Replace("Bearer ", ""), out var id)) return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString())], "QA")), "QA")));
    }
}
