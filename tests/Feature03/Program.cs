using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Logging;
using FollowUpApi.Domain.Interfaces;

var count = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); Console.WriteLine("PASS " + name); count++; }
Check(AccountSecurity.ValidToken(AccountSecurity.NewToken()), "Token entropy/format");
Check(!AccountSecurity.ValidToken("short"), "Malformed token rejected");
Check(!AccountSecurity.StrongPassword("password") && AccountSecurity.StrongPassword("Qa-Test!987"), "Password rules");
foreach (var capability in Capabilities.Names)
{
    Check(Capabilities.Allows("Owner", capability), "Owner capability " + capability);
    Check(!Capabilities.Allows("Counsellor", capability) && !Capabilities.Allows("Staff", capability), "Restricted capability " + capability);
}
Check(!Capabilities.Allows("Admin", "finance.adjust") && !Capabilities.Allows("Admin", "integrations.manage"), "Admin sensitive capability restrictions");
if (!args.Contains("--database")) { Console.WriteLine($"PASS {count} checks. Database checks not requested."); return; }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddEnvironmentVariables().Build();
var connection = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (connection.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only local PostgreSQL is allowed.");
// Read-only collision audit before considering any identity constraints. No identities are printed or merged.
await using (var audit = new NpgsqlConnection(connection.ConnectionString))
{
    await audit.OpenAsync();
    foreach (var (name, sql) in new[] {
        ("email", "SELECT count(*) FROM (SELECT lower(trim(\"Email\")) FROM \"AppUsers\" WHERE NOT \"IsDeleted\" GROUP BY lower(trim(\"Email\")) HAVING count(*) > 1) d"),
        ("mobile", "SELECT count(*) FROM (SELECT regexp_replace(\"Mobile\", '[^0-9]', '', 'g') FROM \"AppUsers\" WHERE NOT \"IsDeleted\" GROUP BY 1 HAVING count(*) > 1) d"),
        ("membership", "SELECT count(*) FROM (SELECT \"CompanyId\", \"UserId\" FROM \"LinkCompanyUsers\" GROUP BY 1,2 HAVING count(*) > 1) d") })
    { await using var command = new NpgsqlCommand(sql, audit); Console.WriteLine($"AUDIT duplicate {name} groups: {await command.ExecuteScalarAsync()}"); }
}
var database = "followup_feature03_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
connection.Database = "postgres";
await using (var admin = new NpgsqlConnection(connection.ConnectionString))
{
    await admin.OpenAsync();
    await using var command = new NpgsqlCommand("CREATE DATABASE \"" + database + "\"", admin);
    await command.ExecuteNonQueryAsync();
}
connection.Database = database;
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
await using var db = new AppDbContext(options);
Check(db.Database.GetMigrations().Count() >= 2, "Migration assembly contains baseline and Feature03");
await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Additive migration applied to isolated database");
Console.WriteLine("QA database retained: " + database);
var hasher = new PasswordHasher<AppUser>();
var owner = new AppUser { Name = "QA Owner", Email = "qa-owner@example.invalid", Mobile = "9990000001" };
var counsellor = new AppUser { Name = "QA Counsellor", Email = "qa-staff@example.invalid", Mobile = "9990000002" };
owner.PasswordHash = hasher.HashPassword(owner, "Qa-Owner!987"); counsellor.PasswordHash = hasher.HashPassword(counsellor, "Qa-Staff!987");
var a = new Company { CompanyName = "QA Feature03 A" }; var b = new Company { CompanyName = "QA Feature03 B" };
db.AddRange(owner, counsellor, a, b);
var ownerLink = new LinkCompanyUser { CompanyId = a.Id, UserId = owner.Id, Role = "Owner", IsPrimaryOwner = true };
var staffLink = new LinkCompanyUser { CompanyId = a.Id, UserId = counsellor.Id, Role = "Counsellor" };
db.AddRange(ownerLink, staffLink);
var lead = new Lead { CompanyId = a.Id, LeadName = "QA restricted", AssignedToUserId = owner.Id };
db.Leads.Add(lead); await db.SaveChangesAsync();
var access = new CompanyAccessService(db);
Check((await access.CheckAccessAsync(b.Id, owner.Id, [])).Status == CompanyAccessStatus.Forbidden, "Tenant A cannot access tenant B");
var leads = new LeadManager(db, access, NullLogger<LeadManager>.Instance, config);
Check(!(await leads.GetLeadDetailsAsync(a.Id, lead.Id, counsellor.Id)).Success, "Counsellor cannot open another assigned enquiry");
Check((await leads.GetLeadDetailsAsync(a.Id, lead.Id, owner.Id)).Success, "Owner retains enquiry access");
staffLink.Status = "Inactive"; await db.SaveChangesAsync();
Check((await access.CheckAccessAsync(a.Id, counsellor.Id, [])).Status == CompanyAccessStatus.Forbidden, "Removed staff denied");
var deliveryConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["Recovery:DeliveryMode"] = "Disabled" }).Build();
var delivery = new RecoveryDelivery(deliveryConfig, new TestEnvironment());
var manager = new AccountRecoveryManager(db, hasher, access, delivery);
async Task<bool> SessionValid(Guid id, long version)
{
    var services = new ServiceCollection().AddSingleton(db).BuildServiceProvider();
    var http = new DefaultHttpContext { RequestServices = services };
    var context = new TokenValidatedContext(http, new AuthenticationScheme("Bearer", "Bearer", typeof(JwtBearerHandler)), new JwtBearerOptions())
    { Principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim("security_version", version.ToString())], "Bearer")) };
    await AccountSecurityRegistration.ValidateSession(context);
    await services.DisposeAsync();
    return context.Result?.Failure is null;
}
Check(await SessionValid(owner.Id, 0), "Current session accepted by server validator");
Check(!await SessionValid(counsellor.Id, 0), "Removed staff session rejected by server validator");
async Task<string> Seed(string purpose, DateTime expiry)
{
    var raw = AccountSecurity.NewToken();
    db.AccountTokens.Add(new AccountToken { TokenHash = AccountSecurity.Hash(raw), Purpose = purpose, UserId = owner.Id,
        SecurityVersion = owner.SecurityVersion, CompanyId = a.Id, InvitedBy = owner.Id, Email = "qa-invite@example.invalid",
        Mobile = "9990000003", Name = "QA Invite", Role = "Staff", ExpiresOn = expiry });
    await db.SaveChangesAsync(); return raw;
}
var expired = await Seed("Reset", DateTime.UtcNow.AddMinutes(-1));
Check(!(await manager.ResetAsync(new(expired, "Qa-New!987"), default)).Success, "Expired reset denied");
var token = await Seed("Reset", DateTime.UtcNow.AddMinutes(15));
Check((await manager.ResetAsync(new(token, "Qa-New!987"), default)).Success, "Reset succeeds");
Check(owner.SecurityVersion == 1, "Reset revokes prior security version");
Check(!await SessionValid(owner.Id, 0), "Old session rejected after reset");
Check(await SessionValid(owner.Id, 1), "New security version accepted");
Check(!(await manager.ResetAsync(new(token, "Qa-New!987"), default)).Success, "Reset reuse denied");
var invitation = await Seed("Invite", DateTime.UtcNow.AddHours(24));
Check((await manager.AcceptAsync(new(invitation, "Qa-Invite!987"), default)).Success, "Invitation accepted");
Check(!(await manager.AcceptAsync(new(invitation, "Qa-Invite!987"), default)).Success, "Invitation reuse denied");
var expiredInvite = await Seed("Invite", DateTime.UtcNow.AddSeconds(-1));
Check(!(await manager.AcceptAsync(new(expiredInvite, "Qa-Invite!987"), default)).Success, "Expired invitation denied");
var raceToken = await Seed("Reset", DateTime.UtcNow.AddMinutes(15));
async Task<bool> Race()
{
    await using var context = new AppDbContext(options);
    return (await new AccountRecoveryManager(context, hasher, new CompanyAccessService(context), delivery)
        .ResetAsync(new(raceToken, "Qa-Raced!987"), default)).Success;
}
var results = await Task.WhenAll(Race(), Race());
Check(results.Count(value => value) == 1, "Concurrent redemption succeeds exactly once");
await db.Entry(owner).ReloadAsync();
var oldVersion = owner.SecurityVersion;
var jwt = new JwtTokenService(Options.Create(new JwtOptions { Issuer = "qa", Audience = "qa", Key = new string('x', 64) }));
var auth = new AuthManager(db, hasher, jwt, NullLogger<AuthManager>.Instance);
Check((await auth.ChangePasswordAsync(owner.Id, new ChangePasswordRequest { CurrentPassword = "Qa-Raced!987", NewPassword = "Qa-Changed!987" })).Success, "Password change succeeds");
Check(!await SessionValid(owner.Id, oldVersion), "Password change rejects prior sessions");
Check(await access.HasCapabilityAsync(a.Id, owner.Id, "integrations.manage"), "Owner capability checked against live membership");
Check(!await access.HasCapabilityAsync(b.Id, owner.Id, "team.manage"), "Capability cannot cross tenants");
var pickupConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> {
    ["Recovery:DeliveryMode"] = "TestPickup", ["Recovery:FrontendOrigin"] = "http://localhost:5173" }).Build();
var pickup = new RecoveryDelivery(pickupConfig, new TestEnvironment());
var pickupManager = new AccountRecoveryManager(db, hasher, access, pickup);
await pickupManager.IssueResetAsync(owner.Email, default);
var mailbox = Path.Combine(Directory.GetCurrentDirectory(), ".local-security-mail");
var mailFile = Directory.GetFiles(mailbox, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).First();
using var mail = JsonDocument.Parse(await File.ReadAllTextAsync(mailFile));
Check(mail.RootElement.GetProperty("test_delivery_only").GetBoolean()
    && mail.RootElement.GetProperty("body").GetString()!.Contains("/#/reset-password?token="), "Explicitly labelled local recovery delivery");
var inviteResult = await pickupManager.InviteAsync(a.Id, owner.Id, new("qa-delivery@example.invalid", "9990000004", "QA Delivery", "Staff"), default);
Check(inviteResult.Success, "Invitation adapter delivers to local test mailbox");
Check(!(await pickupManager.InviteAsync(a.Id, counsellor.Id, new("qa-denied@example.invalid", "9990000005", "QA Denied", "Admin"), default)).Success, "Removed counsellor cannot invite staff");
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.Logging.ClearProviders();
builder.Configuration.AddConfiguration(pickupConfig);
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection.ConnectionString));
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<ICompanyAccessService, CompanyAccessService>();
builder.Services.AddScoped<AccountRecoveryManager>();
builder.Services.AddSingleton<RecoveryDelivery>();
builder.Services.AddSingleton<RecoveryQueue>();
builder.Services.AddHostedService(p => p.GetRequiredService<RecoveryQueue>());
builder.Services.AddAuthentication("Bearer").AddJwtBearer();
builder.Services.AddAuthorization();
builder.Services.AddAccountRateLimits();
await using var app = builder.Build();
app.Urls.Add("http://127.0.0.1:0");
app.UseAuthentication(); app.UseAuthorization(); app.UseRateLimiter(); app.MapAccountRecoveryEndpoints();
await app.StartAsync();
var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
using var client = new HttpClient { BaseAddress = new Uri(address) };
var known = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = owner.Email });
var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "not-an-account@example.invalid" });
Check(known.IsSuccessStatusCode && unknown.IsSuccessStatusCode
    && await known.Content.ReadAsStringAsync() == await unknown.Content.ReadAsStringAsync(), "HTTP recovery responses do not enumerate accounts");
for (var i = 0; i < 3; i++) await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "not-an-account@example.invalid" });
var limited = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = owner.Email });
Check((int)limited.StatusCode == 429 && limited.Headers.RetryAfter is not null, "HTTP recovery rate limit and retry header");
var deniedInvite = await client.PostAsJsonAsync($"/api/companies/{a.Id}/invitations", new { email = owner.Email, mobile = owner.Mobile, name = "QA", role = "Admin" });
Check((int)deniedInvite.StatusCode == 401, "HTTP invitations require authentication");
await app.StopAsync();
Console.WriteLine($"PASS {count} Feature03 checks; no live email sent.");

sealed class TestEnvironment : IWebHostEnvironment
{
    public string EnvironmentName { get; set; } = "Development";
    public string ApplicationName { get; set; } = "Feature03Tests";
    public string WebRootPath { get; set; } = "";
    public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    public string ContentRootPath { get; set; } = Directory.GetCurrentDirectory();
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
