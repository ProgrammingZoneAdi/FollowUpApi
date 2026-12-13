using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Leads;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FollowUpApi.Domain.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

var count = 0;
void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message); count++; }
JsonElement Json(object? data) => JsonSerializer.SerializeToElement(data);
foreach (var raw in new[] { "9876543210", "09876543210", "+91 98765 43210", "0091-98765-43210" })
    Check(PhoneIdentity.Parse(raw, "IN").Canonical == "+919876543210", "IN variant canonicalizes: " + raw);
Check(PhoneIdentity.Parse("bad legacy / ask parent", "IN").Canonical == null, "Unresolved raw remains nullable");
Check(PhoneIdentity.Parse("123", "IN").Canonical == null, "Invalid number is not treated as valid canonical");
Check(PhoneIdentity.Parse("020 7946 0018", "GB").Canonical == "+442079460018", "Explicit non-IN region");
if (!args.Contains("--database")) { Console.WriteLine($"PASS {count} phone checks; database tests not requested."); return; }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddEnvironmentVariables().Build();
var connection = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (connection.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only local PostgreSQL is permitted.");
await using (var audit = new NpgsqlConnection(connection.ConnectionString))
{
    await audit.OpenAsync();
    await using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name='AppUsers' AND column_name='SecurityVersion')", audit);
    Console.WriteLine("Existing DB Feature03 column present (read-only): " + await command.ExecuteScalarAsync());
}
var name = "followup_feature04_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
connection.Database = "postgres";
await using (var admin = new NpgsqlConnection(connection.ConnectionString))
{
    await admin.OpenAsync(); await using var command = new NpgsqlCommand("CREATE DATABASE \"" + name + "\"", admin); await command.ExecuteNonQueryAsync();
}
connection.Database = name;
Console.WriteLine("Retained QA database: " + name);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
await using var db = new AppDbContext(options);
await db.GetService<IMigrator>().MigrateAsync("20261202173157_AccountRecoverySessions");
var a = new Company { CompanyName = "QA Feature04 A" }; var b = new Company { CompanyName = "QA Feature04 B" };
var owner = new AppUser { Name = "QA Owner", Email = "owner-f04@example.invalid", Mobile = "9990000010" };
var staff = new AppUser { Name = "QA Counsellor", Email = "staff-f04@example.invalid", Mobile = "9990000011" };
var other = new AppUser { Name = "QA Other", Email = "other-f04@example.invalid", Mobile = "9990000012" };
// Seed only historical columns before upgrading; the current EF Company model has later fields.
foreach (var company in new[] { a, b })
    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Companies\" (\"Id\",\"CompanyName\",\"OwnerName\",\"Mobile\",\"Email\",\"Status\",\"CreatedOn\",\"IsDeleted\") VALUES ({company.Id},{company.CompanyName},'','','','Active',{company.CreatedOn},false)");
db.AddRange(owner, staff, other);
db.AddRange(new LinkCompanyUser { CompanyId = a.Id, UserId = owner.Id, Role = "Owner" },
    new LinkCompanyUser { CompanyId = a.Id, UserId = staff.Id, Role = "Counsellor" },
    new LinkCompanyUser { CompanyId = a.Id, UserId = other.Id, Role = "Counsellor" },
    new LinkCompanyUser { CompanyId = b.Id, UserId = other.Id, Role = "Owner" });
await db.SaveChangesAsync();
var oldIds = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
var phones = new[] { "9876543210", "+91 98765 43210", "ask guardian", "not a phone" };
for (var i = 0; i < oldIds.Length; i++)
{
    var id = oldIds[i]; var raw = phones[i]; var student = "QA Legacy " + i;
    var assigned = i == 0 ? staff.Id : other.Id;
    await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"Leads\" (\"Id\",\"CompanyId\",\"LeadName\",\"Mobile\",\"Email\",\"Status\",\"Priority\",\"LostReason\",\"CreatedOn\",\"IsDeleted\",\"AssignedToUserId\") VALUES ({id},{a.Id},{student},{raw},'', 'New','Normal','',{DateTime.UtcNow},{i == 3},{assigned})");
}
await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"LeadFollowUps\" (\"Id\",\"CompanyId\",\"LeadId\",\"FollowUpDate\",\"FollowUpType\",\"Remark\",\"StatusAfterFollowUp\",\"CreatedOn\",\"CreatedBy\",\"IsDeleted\") VALUES ({Guid.NewGuid()},{a.Id},{oldIds[0]},{DateTime.UtcNow},'Call','QA historical note','',{DateTime.UtcNow},{staff.Id},false)");
await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO \"LeadStatusHistories\" (\"Id\",\"CompanyId\",\"LeadId\",\"OldStatus\",\"NewStatus\",\"Remarks\",\"CreatedOn\",\"CreatedBy\",\"IsDeleted\") VALUES ({Guid.NewGuid()},{a.Id},{oldIds[0]},'','New','QA historical status',{DateTime.UtcNow},{staff.Id},false)");
db.ChangeTracker.Clear();
await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Feature04 migration upgrades populated legacy schema");
var compatibility = new ApplicantCompatibility(db, config);
// Simulate an interruption after one committed unit, then resume via normal batch workflow.
await using (var tx = await db.Database.BeginTransactionAsync())
{
    await compatibility.LockAsync(a.Id, default);
    await compatibility.EnsureLegacyAsync(await db.Leads.SingleAsync(x => x.Id == oldIds[0]), default);
    await db.SaveChangesAsync(); await tx.CommitAsync();
}
db.ChangeTracker.Clear();
var report = Json(await compatibility.BackfillAsync(2, default));
Check(report.GetProperty("processed").GetInt32() == 3 && report.GetProperty("counts_reconcile").GetBoolean(), "Resumed backfill reconciles counts after committed partial batch");
var rerun = Json(await compatibility.BackfillAsync(2, default));
Check(rerun.GetProperty("processed").GetInt32() == 0 && rerun.GetProperty("pending").GetInt64() == 0, "Backfill rerun idempotent");
Check(await db.Applicants.CountAsync(x => x.LegacyLeadId != null) == 4, "One unique legacy mapping per lead including soft-deleted");
Check(await db.ContactPoints.CountAsync(x => x.CanonicalValue == "+919876543210") == 1, "Legacy valid variants share one contact");
Check(await db.ContactPoints.CountAsync(x => x.CanonicalValue == null) == 2, "Unresolved legacy contacts retain null independently");
Check(await db.Leads.CountAsync(x => oldIds.Contains(x.Id)) == 4 && await db.LeadFollowUps.CountAsync() == 1 && await db.LeadStatusHistories.CountAsync() == 1, "Legacy GUIDs and history survive migration/backfill");
var access = new CompanyAccessService(db);
var manager = new ApplicantManager(db, access, config);
var leadManager = new LeadManager(db, access, NullLogger<LeadManager>.Instance, config);
var visible = Json((await manager.MatchesAsync(a.Id, staff.Id, "9876543210", default)).Data);
Check(visible.GetProperty("matches").GetArrayLength() == 1 && !visible.ToString().Contains("QA Legacy 1"), "Counsellor match response excludes sibling assigned to someone else");
Check(!(await manager.MatchesAsync(b.Id, staff.Id, "9876543210", default)).Success, "Cross-tenant match search denied");
Check(!(await manager.DetailAsync(a.Id, oldIds[1], staff.Id, default)).Success, "Changing enquiry URL cannot expose another counsellor's applicant");
var first = await db.Leads.AsNoTracking().SingleAsync(x => x.Id == oldIds[0]);
var applicant = await db.Applicants.AsNoTracking().SingleAsync(x => x.Id == first.ApplicantId);
var course1 = new Course { CompanyId = a.Id, CourseName = "QA Maths" }; var course2 = new Course { CompanyId = a.Id, CourseName = "QA Coding" }; db.AddRange(course1, course2); await db.SaveChangesAsync();
CreateLeadRequest Request(string student, string phone, string decision = "DifferentApplicant") => new() { LeadName = student, Mobile = phone, ApplicantDecision = decision, ContactRelationship = "Parent", CourseId = course1.Id };
var repeat = Request("QA returning student", "0091 9876543210", "SameApplicant"); repeat.ApplicantId = applicant.Id; repeat.ApplicantVersion = applicant.Version; repeat.CourseId = course2.Id;
var created = await leadManager.CreateLeadAsync(a.Id, staff.Id, repeat);
Check(created.Success, "Same student creates another course enquiry through legacy lead API");
db.ChangeTracker.Clear();
Check(await db.Leads.CountAsync(x => x.ApplicantId == applicant.Id) == 2, "Returning enquiries share explicit applicant");
var sibling = await leadManager.CreateLeadAsync(a.Id, other.Id, Request("QA Sibling", "+91 (98765) 43210"));
Check(sibling.Success, "Sibling explicitly shares parent phone"); db.ChangeTracker.Clear();
var siblingLead = await db.Leads.SingleAsync(x => x.Id == sibling.Data!.LeadId);
Check(siblingLead.ApplicantId != applicant.Id && siblingLead.ContactPointId == first.ContactPointId, "Siblings remain separate people with one contact");
var deniedSame = Request("QA hidden link", "9876543210", "SameApplicant"); deniedSame.ApplicantId = siblingLead.ApplicantId; deniedSame.ApplicantVersion = 1;
Check(!(await leadManager.CreateLeadAsync(a.Id, staff.Id, deniedSame)).Success, "Counsellor cannot link hidden applicant ID"); db.ChangeTracker.Clear();
Check(!(await leadManager.CreateLeadAsync(a.Id, owner.Id, Request("QA ambiguous", "9876543210", "New"))).Success, "Visible matches require explicit decision"); db.ChangeTracker.Clear();
var detail = Json((await manager.DetailAsync(a.Id, first.Id, staff.Id, default)).Data);
Check(detail.GetProperty("related_enquiries").GetArrayLength() == 2 && detail.GetProperty("contact").GetProperty("affected_applicants").ValueKind == JsonValueKind.Null, "Related enquiries filtered and shared counts hidden from counsellor");
Check(!(await manager.EditContactAsync(a.Id, first.ContactPointId!.Value, staff.Id, new("9123456789", 1, true, "QA denied"), default)).Success, "Counsellor cannot edit shared contact");
var contact = await db.ContactPoints.AsNoTracking().SingleAsync(x => x.Id == first.ContactPointId);
Check(!(await manager.EditContactAsync(a.Id, contact.Id, owner.Id, new("9123456789", contact.Version + 5, true, "QA stale"), default)).Success, "Stale shared contact edit rejected");
var edited = await manager.EditContactAsync(a.Id, contact.Id, owner.Id, new("9123456789", contact.Version, true, "QA guardian confirmed new phone"), default);
Check(edited.Success, "Explicit shared edit updates permitted scope"); db.ChangeTracker.Clear();
Check(await db.Leads.Where(x => x.ContactPointId == contact.Id).AllAsync(x => x.Mobile == "919123456789"), "Shared contact projection consistent across linked enquiries");
Check(await db.ApplicantContacts.AnyAsync(x => x.RawValue == "+91 98765 43210"), "Original raw input retained after shared edit");
Check(await db.ApplicantAudits.AnyAsync(x => x.Action == "SharedContactEdit"), "Shared edit has audit evidence");
var reviewLead = await leadManager.CreateLeadAsync(a.Id, owner.Id, Request("QA possible duplicate", "9123456789", "Review")); Check(reviewLead.Success, "Duplicate-review action creates separate applicant"); db.ChangeTracker.Clear();
var reviewed = await db.Leads.SingleAsync(x => x.Id == reviewLead.Data!.LeadId);
var reviewApp = await db.Applicants.AsNoTracking().SingleAsync(x => x.Id == reviewed.ApplicantId);
Check(reviewApp.NeedsReview && Json((await manager.ReviewAsync(a.Id, owner.Id, default)).Data).GetProperty("rows").GetArrayLength() >= 2, "Review queue includes explicit duplicate and unresolved legacy values");
var source = await db.Applicants.AsNoTracking().SingleAsync(x => x.Id == siblingLead.ApplicantId);
var target = await db.Applicants.AsNoTracking().SingleAsync(x => x.Id == applicant.Id);
var mergeRequest = new ApplicantDecisionRequest(target.Id, source.Version, target.Version, "QA independently verified same person", true);
Check(!(await manager.DecideAsync(a.Id, source.Id, staff.Id, mergeRequest, true, default)).Success, "Counsellor cannot merge");
Check((await manager.DecideAsync(a.Id, source.Id, owner.Id, mergeRequest, true, default)).Success, "Explicit owner merge maps enquiries without deletion"); db.ChangeTracker.Clear();
Check(await db.Leads.AnyAsync(x => x.Id == siblingLead.Id && x.ApplicantId == target.Id) && await db.Applicants.AnyAsync(x => x.Id == source.Id && x.MergedIntoId == target.Id), "Merge keeps source identity and original enquiry GUID");
Check(await db.ApplicantAudits.AnyAsync(x => x.ApplicantId == source.Id && x.Action == "Merge" && x.MappingJson.Contains(siblingLead.Id.ToString())), "Merge audit records exact moved lead mapping");
Check(await db.LeadFollowUps.CountAsync() == 1, "Merge preserves follow-up history");
Check(!(await manager.DecideAsync(a.Id, source.Id, owner.Id, mergeRequest, true, default)).Success, "Repeated merge does not reapply"); db.ChangeTracker.Clear();
async Task<ServiceResult<LeadResponse>> Concurrent(string student)
{
    await using var context = new AppDbContext(options);
    return await new LeadManager(context, new CompanyAccessService(context), NullLogger<LeadManager>.Instance, config)
        .CreateLeadAsync(a.Id, owner.Id, Request(student, "9988776655"));
}
var concurrent = await Task.WhenAll(Concurrent("QA concurrent sibling A"), Concurrent("QA concurrent sibling B"));
Check(concurrent.All(x => x.Success), "Simultaneous explicit sibling writes both succeed");
Check(await db.ContactPoints.CountAsync(x => x.CompanyId == a.Id && x.CanonicalValue == "+919988776655") == 1, "Simultaneous phone writes create one canonical contact");
// Direct DB constraint check: a foreign tenant's contact must not link to this tenant.
await using (var isolated = new AppDbContext(options))
{
    var foreign = new ContactPoint { CompanyId = b.Id, RawValue = "9988776655", CanonicalValue = "+919988776655" };
    isolated.ContactPoints.Add(foreign); await isolated.SaveChangesAsync();
    isolated.ApplicantContacts.Add(new ApplicantContact { CompanyId = a.Id, ApplicantId = target.Id, ContactPointId = foreign.Id });
    try { await isolated.SaveChangesAsync(); Check(false, "Cross-tenant composite FK"); }
    catch (DbUpdateException) { Check(true, "Database rejects cross-tenant contact relationship"); }
}
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
builder.Logging.ClearProviders(); builder.Configuration.AddConfiguration(config);
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection.ConnectionString));
builder.Services.AddScoped<ICompanyAccessService, CompanyAccessService>();
builder.Services.AddScoped<ILeadManager, LeadManager>(); builder.Services.AddScoped<ApplicantManager>();
var jwtOptions = new JwtOptions { Issuer = "Feature04-QA", Audience = "Feature04-QA", Key = new string('q', 64) };
var tokens = new JwtTokenService(Options.Create(jwtOptions));
builder.Services.AddAuthentication("Bearer").AddJwtBearer(o => {
    o.Events = new JwtBearerEvents { OnTokenValidated = AccountSecurityRegistration.ValidateSession };
    o.TokenValidationParameters = new TokenValidationParameters { ValidateIssuer = true, ValidIssuer = jwtOptions.Issuer,
        ValidateAudience = true, ValidAudience = jwtOptions.Audience, ValidateLifetime = true, ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)) };
});
builder.Services.AddAuthorization();
await using var app = builder.Build(); app.Urls.Add("http://127.0.0.1:0");
app.UseAuthentication(); app.UseAuthorization(); app.MapApplicantEndpoints(); app.MapLeadEndpoints();
await app.StartAsync();
using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
var unauthorized = await client.GetAsync($"/api/companies/{a.Id}/leads/{first.Id}/applicant");
Check((int)unauthorized.StatusCode == 401, "HTTP applicant detail requires authentication");
client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.CreateAccessToken(staff).AccessToken);
var ownDetail = await client.GetAsync($"/api/companies/{a.Id}/leads/{first.Id}/applicant");
Check(ownDetail.IsSuccessStatusCode, "HTTP own applicant detail route works with validated JWT");
var hiddenDetail = await client.GetAsync($"/api/companies/{a.Id}/leads/{oldIds[1]}/applicant");
Check((int)hiddenDetail.StatusCode == 404, "HTTP object-ID change cannot reveal restricted detail");
var wrongTenant = await client.PostAsJsonAsync($"/api/companies/{b.Id}/applicants/matches", new { phone = "9123456789" });
Check((int)wrongTenant.StatusCode == 403, "HTTP cross-tenant matches denied");
var hiddenMatches = await client.PostAsJsonAsync($"/api/companies/{a.Id}/applicants/matches", new { phone = "9123456789" });
Check(hiddenMatches.IsSuccessStatusCode && !(await hiddenMatches.Content.ReadAsStringAsync()).Contains("QA Legacy 1"), "HTTP match JSON contains only permitted context");
var forbiddenEdit = await client.PatchAsJsonAsync($"/api/companies/{a.Id}/contacts/{contact.Id}", new { phone = "9988776655", expected_version = 2, confirm_shared_scope = true, reason = "QA forbidden" });
Check((int)forbiddenEdit.StatusCode == 403, "HTTP shared edit capability enforced");
var legacyRead = await client.GetAsync($"/api/companies/{a.Id}/leads/{first.Id}");
Check(legacyRead.IsSuccessStatusCode && (await legacyRead.Content.ReadAsStringAsync()).Contains(first.Id.ToString()), "Existing lead detail route and GUID preserved");
client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.CreateAccessToken(owner).AccessToken);
var createdHttp = await client.PostAsJsonAsync($"/api/companies/{a.Id}/leads", Request("QA HTTP sibling", "9988776655"));
Check((int)createdHttp.StatusCode == 201, "Legacy HTTP create supports explicit shared-number applicant");
var reviewHttp = await client.GetAsync($"/api/companies/{a.Id}/applicants/review");
Check(reviewHttp.IsSuccessStatusCode, "HTTP review queue route has no ambiguity");
await app.StopAsync();
Console.WriteLine("BACKFILL " + report);
Console.WriteLine($"PASS {count} Feature04 checks. No application database mutations; QA database retained.");
