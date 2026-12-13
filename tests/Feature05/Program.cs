using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.DataTransfer;
using FollowUpApi.Features.Leads;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;
using FollowUpApi.Features.Courses;
using FollowUpApi.Features.LeadSources;
using FollowUpApi.Features.CompanyUsers;
using FollowUpApi.Features.Workspace;
using Npgsql;

var checks = 0;
void Check(bool ok, string label) { if (!ok) throw new Exception(label); Console.WriteLine("PASS " + label); checks++; }
async Task Reject<T>(Func<Task> action, string label) where T : Exception { try { await action(); } catch (T) { Check(true, label); return; } throw new Exception("Expected rejection: " + label); }
JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);
var parsed = TabularFiles.Read(Bytes("name,phone,email\r\n\"Student, One\",9876543210,\"line1\nline2\"\r\n"), "test.csv");
Check(parsed.Count == 2 && parsed[1][0] == "Student, One" && parsed[1][2] == "line1\nline2", "CSV quotes, multiline cells and trailing newline");
Check(TabularFiles.Read(Bytes("\uFEFFname,phone\nStudent,9876543210"), "bom.csv")[0][0] == "name", "UTF-8 BOM");
foreach (var attack in new[] { "=1+1", "+cmd", "-2+3", "@SUM(A1)", " \t=HYPERLINK(\"bad\")", "\r=1" }) Check(TabularFiles.Cell(attack).StartsWith("\"'"), "CSV formula neutralized");
Check(TabularFiles.Cell("A \"quoted\" name") == "\"A \"\"quoted\"\" name\"", "CSV quote escaping");
await Reject<InvalidDataException>(() => Task.Run(() => TabularFiles.Read(new byte[TabularFiles.MaxBytes + 1], "large.csv")), "Upload size limit");
await Reject<InvalidDataException>(() => Task.Run(() => TabularFiles.Read(Bytes("name,name\na,b"), "bad.csv")), "Duplicate headers rejected");
await Reject<InvalidDataException>(() => Task.Run(() => TabularFiles.Read(Bytes("name,phone\n" + string.Join("\n", Enumerable.Repeat("A,9876543210", 1001))), "rows.csv")), "Row limit enforced");
byte[] Workbook(string cell)
{
    using var output = new MemoryStream();
    using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
    {
        void Part(string path, string text) { using var writer = new StreamWriter(zip.CreateEntry(path).Open()); writer.Write(text); }
        Part("xl/workbook.xml", "<workbook xmlns:r='http://schemas.openxmlformats.org/officeDocument/2006/relationships'><sheets><sheet name='Import' r:id='rId1'/></sheets></workbook>");
        Part("xl/_rels/workbook.xml.rels", "<Relationships><Relationship Id='rId1' Target='worksheets/sheet1.xml'/></Relationships>");
        Part("xl/worksheets/sheet1.xml", "<worksheet><sheetData><row r='1'><c r='A1' t='inlineStr'><is><t>name</t></is></c><c r='B1' t='inlineStr'><is><t>phone</t></is></c></row><row r='2'><c r='A2' t='inlineStr'><is><t>Student</t></is></c>" + cell + "</row></sheetData></worksheet>");
    }
    return output.ToArray();
}
Check(TabularFiles.Read(Workbook("<c r='B2'><v>9876543210</v></c>"), "test.xlsx")[1][1] == "9876543210", "XLSX numeric phone preserved without formatting guess");
await Reject<InvalidDataException>(() => Task.Run(() => TabularFiles.Read(Workbook("<c r='B2'><f>1+1</f><v>2</v></c>"), "formula.xlsx")), "XLSX formulas rejected without execution");
if (!args.Contains("--database")) { Console.WriteLine($"PASS {checks} file checks; database checks not requested."); return; }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddEnvironmentVariables().Build();
var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (cs.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only isolated local PostgreSQL testing is permitted.");
cs.Database = "postgres";
var database = "followup_feature05_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using (var admin = new NpgsqlConnection(cs.ConnectionString)) { await admin.OpenAsync(); await using var command = new NpgsqlCommand("CREATE DATABASE \"" + database + "\"", admin); await command.ExecuteNonQueryAsync(); }
cs.Database = database; Console.WriteLine("Retained isolated QA database: " + database);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db = new AppDbContext(options); await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Additive import migration applies to isolated database");
var a = new Company { CompanyName = "QA Import A" }; var b = new Company { CompanyName = "QA Import B" };
var owner = new AppUser { Name = "Owner", Email = "owner-f05@example.invalid", Mobile = "9990011000" };
var staff = new AppUser { Name = "Counsellor", Email = "staff-f05@example.invalid", Mobile = "9990011001" };
db.AddRange(a, b, owner, staff); db.AddRange(new LinkCompanyUser { CompanyId = a.Id, UserId = owner.Id, Role = "Owner" }, new LinkCompanyUser { CompanyId = a.Id, UserId = staff.Id, Role = "Counsellor" });
var course = new Course { CompanyId = a.Id, CourseName = "Maths", Duration = "One year" }; db.Add(course); await db.SaveChangesAsync();
ImportManager Manager(AppDbContext context) => new(context, new CompanyAccessService(context), new LeadManager(context, new CompanyAccessService(context), NullLogger<LeadManager>.Instance, config), config);
var m = Manager(db);
var content = Bytes("name,phone,course\nSibling A,9876543210,Maths\nSibling B,+91 98765 43210,Maths\nInvalid,123,Missing\nRepeated,9876543210,Maths\nSkip,9990000000,\nFormula =name,9988776655,Maths");
var upload = Json(await m.Upload(a.Id, owner.Id, content, "mixed.csv", default)); var id = upload.GetProperty("id").GetGuid();
Check(Json(await m.Upload(a.Id, owner.Id, content, "renamed.csv", default)).GetProperty("id").GetGuid() == id, "Identical file resumes same job even after rename");
await Reject<UnauthorizedAccessException>(() => m.Upload(a.Id, staff.Id, content, "x.csv", default), "Counsellor cannot import");
await Reject<UnauthorizedAccessException>(() => m.View(b.Id, owner.Id, id, default), "Cross-tenant job access denied");
await m.Map(a.Id, owner.Id, id, new MapImport(1, new() { ["name"] = 0, ["phone"] = 1, ["course"] = 2 }), default);
var stored = await db.ImportRows.Where(x => x.JobId == id).OrderBy(x => x.Number).ToListAsync();
Check(stored.Count == 6 && stored[1].Error.Contains("Shared") && stored[2].Error.Contains("mapping"), "Preview flags shared-parent and missing mappings");
await Reject<ImportConflict>(() => m.Map(a.Id, owner.Id, id, new MapImport(1, new() { ["name"] = 0, ["phone"] = 1 }), default), "Stale mapping version rejected");
async Task Decide(int index, string decision, CreateLeadRequest? request = null, Guid? existing = null)
{
    db.ChangeTracker.Clear(); var row = await db.ImportRows.SingleAsync(x => x.JobId == id && x.Number == index + 2);
    await m.Decide(a.Id, owner.Id, id, row.Id, new DecideImportRow(row.Version, decision, request ?? JsonSerializer.Deserialize<CreateLeadRequest>(row.RequestJson)!, existing), default);
}
await Decide(0, "New"); await Decide(1, "DifferentApplicant"); await Decide(4, "Skip"); await Decide(5, "New");
await m.Execute(a.Id, owner.Id, id, default);
db.ChangeTracker.Clear(); var first = await db.Leads.SingleAsync(x => x.CompanyId == a.Id && x.LeadName == "Sibling A"); var sibling = await db.Leads.SingleAsync(x => x.CompanyId == a.Id && x.LeadName == "Sibling B");
Check(first.ApplicantId != sibling.ApplicantId && first.ContactPointId == sibling.ContactPointId, "Siblings share canonical contact but not applicant identity");
await Decide(3, "Link", existing: first.Id); await m.Execute(a.Id, owner.Id, id, default);
Check(await db.Leads.CountAsync() == 3, "Link existing enquiry does not create or overwrite a lead");
await Reject<InvalidDataException>(() => Decide(2, "New"), "Invalid row cannot be marked ready");
// A permission/mapping change after review produces a durable failure, not a partial lead.
await Decide(2, "New", new CreateLeadRequest { LeadName = "Corrected", Mobile = "9123456789", CourseId = course.Id });
db.ChangeTracker.Clear(); (await db.Courses.SingleAsync(x => x.Id == course.Id)).Status = "Inactive"; await db.SaveChangesAsync();
var results = Json(await m.Execute(a.Id, owner.Id, id, default)).GetProperty("counts");
Check(results.GetProperty("imported").GetInt32() == 3 && results.GetProperty("linked").GetInt32() == 1 && results.GetProperty("skipped").GetInt32() == 1 && results.GetProperty("failed").GetInt32() == 1, "Mixed results reconcile exactly to six rows");
Check(await db.Leads.CountAsync() == 3 && await db.LeadStatusHistories.CountAsync() == 3, "Failed execution leaves no partial enquiry/history");
await m.Execute(a.Id, owner.Id, id, default); Check(await db.Leads.CountAsync() == 3, "Repeated execution does not duplicate accepted rows");
await Decide(2, "New", new CreateLeadRequest { LeadName = "Corrected", Mobile = "9123456789" }); await m.Execute(a.Id, owner.Id, id, default);
Check(await db.Leads.CountAsync() == 4, "Explicit retry of corrected failed row succeeds once");
var before = first.Email; Check((await db.Leads.SingleAsync(x => x.Id == first.Id)).Email == before, "Link with empty cells preserves existing values");
var applicant = await db.Applicants.SingleAsync(x => x.Id == first.ApplicantId);
var nextFile = Json(await m.Upload(a.Id, owner.Id, Bytes("name,phone\nReturn student,9876543210"), "return.csv", default));
var nextId = nextFile.GetProperty("id").GetGuid();
await m.Map(a.Id, owner.Id, nextId, new MapImport(1, new() { ["name"] = 0, ["phone"] = 1 }), default);
var nextRow = await db.ImportRows.SingleAsync(x => x.JobId == nextId);
await m.Decide(a.Id, owner.Id, nextId, nextRow.Id, new DecideImportRow(nextRow.Version, "SameApplicant", new CreateLeadRequest { LeadName = "Return", Mobile = "9876543210", ApplicantId = applicant.Id, ApplicantVersion = applicant.Version }, null), default);
await m.Execute(a.Id, owner.Id, nextId, default);
Check(await db.Leads.CountAsync(x => x.ApplicantId == applicant.Id) == 2, "Explicit return enquiry links to existing applicant");
// Interrupted batch: first 20 commit, then a fresh DbContext resumes alongside another caller.
var batchFile = Bytes("name,phone\n" + string.Join("\n", Enumerable.Range(0, 25).Select(i => $"Batch {i},9876543210")));
var batchId = Json(await m.Upload(a.Id, owner.Id, batchFile, "batch.csv", default)).GetProperty("id").GetGuid();
await m.Map(a.Id, owner.Id, batchId, new MapImport(1, new() { ["name"] = 0, ["phone"] = 1 }), default);
foreach (var row in await db.ImportRows.Where(x => x.JobId == batchId).ToListAsync()) await m.Decide(a.Id, owner.Id, batchId, row.Id, new DecideImportRow(row.Version, "DifferentApplicant", JsonSerializer.Deserialize<CreateLeadRequest>(row.RequestJson)!, null), default);
await m.Execute(a.Id, owner.Id, batchId, default);
Check(await db.ImportRows.CountAsync(x => x.JobId == batchId && x.Status == "Imported") == 20, "Bounded execution commits first 20 rows");
await using (var db2 = new AppDbContext(options)) await using (var db3 = new AppDbContext(options)) await Task.WhenAll(Manager(db2).Execute(a.Id, owner.Id, batchId, default), Manager(db3).Execute(a.Id, owner.Id, batchId, default));
db.ChangeTracker.Clear(); Check(await db.ImportRows.CountAsync(x => x.JobId == batchId && x.Status == "Imported") == 25 && await db.Leads.CountAsync(x => x.LeadName.StartsWith("Batch")) == 25, "Fresh-context concurrent resume has no duplicates");
Check((await m.Errors(a.Id, owner.Id, id, default)).Length > 0, "Downloadable reconciliation report");
Check(await db.DataExportAudits.AnyAsync(x => x.Kind == "ImportResults" && x.CompanyId == a.Id && x.CreatedBy == owner.Id), "Import report download is audited");
var builder = WebApplication.CreateBuilder(); builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs.ConnectionString)); builder.Services.AddSingleton<IConfiguration>(config);
builder.Services.AddScoped<ICompanyAccessService, CompanyAccessService>(); builder.Services.AddScoped<ILeadManager, LeadManager>(); builder.Services.AddScoped<ImportManager>();
builder.Services.AddScoped<ICourseManager, CourseManager>(); builder.Services.AddScoped<ILeadSourceManager, LeadSourceManager>(); builder.Services.AddScoped<IUserManager, UserManager>(); builder.Services.AddScoped<ApplicantManager>();
builder.Services.AddScoped<Microsoft.AspNetCore.Identity.IPasswordHasher<AppUser>, Microsoft.AspNetCore.Identity.PasswordHasher<AppUser>>();
builder.Services.AddScoped<IFollowUpManager, FollowUpManager>(); builder.Services.AddScoped<WorkspaceManager>();
builder.Services.AddScoped<FollowUpApi.Features.Education.EducationManager>();
builder.Services.AddAuthentication("QA").AddScheme<AuthenticationSchemeOptions, QaAuth>("QA", _ => { }); builder.Services.AddAuthorization();
await using var app = builder.Build(); app.UseAuthentication(); app.UseAuthorization(); app.MapDataTransferEndpoints();
if (args.Contains("--serve"))
{
    app.MapCourseEndpoints(); app.MapLeadSourceEndpoints(); app.MapCompanyUserEndpoints(); app.MapApplicantEndpoints();
    app.MapWorkspaceEndpoints(); app.MapLeadEndpoints();
    FollowUpApi.Features.Education.EducationEndpoints.MapEducationEndpoints(app);
    app.MapGet("/assets/js/runtime-config.js", (Microsoft.AspNetCore.Http.HttpRequest req) => Microsoft.AspNetCore.Http.Results.Text("window.FollowUpRuntime=" + JsonSerializer.Serialize(new { environment = "development", apiBaseUrl = "http://" + req.Host }) + ";", "application/javascript"));
    var qaSession = JsonSerializer.Serialize(new { access_token = owner.Id.ToString(), expires_on = DateTime.UtcNow.AddHours(2), user = new { user_id = owner.Id, name = "QA owner (isolated test)" }, companies = new[] { new { company_id = a.Id, company_name = "QA Import A — not production", role = "Owner" } }, active_company_id = a.Id });
    app.MapGet("/qa", () => Microsoft.AspNetCore.Http.Results.Content("<!doctype html><title>Isolated Feature05 QA</title><h1>Isolated Feature05 test database</h1><p>No production account or real customer data is used. Test authentication only.</p><button id='enter'>Open test workspace</button><script>document.getElementById('enter').onclick=()=>{sessionStorage.setItem('followup.auth.session'," + JsonSerializer.Serialize(qaSession) + ");location.href='/index.html#/data';};</script>", "text/html"));
    app.UseStaticFiles(new StaticFileOptions { FileProvider = new PhysicalFileProvider(Path.GetFullPath("frontend/followup_app/www")) });
}
await app.StartAsync();
var url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single(); using var http = new HttpClient { BaseAddress = new Uri(url) };
http.DefaultRequestHeaders.Add("X-QA-Actor", staff.Id.ToString());
Check((int)(await http.GetAsync($"/api/companies/{a.Id}/data/export")).StatusCode == 403, "HTTP unauthorized export rejected");
http.DefaultRequestHeaders.Remove("X-QA-Actor"); http.DefaultRequestHeaders.Add("X-QA-Actor", owner.Id.ToString());
Check((int)(await http.GetAsync($"/api/companies/{b.Id}/data/export")).StatusCode == 403, "HTTP cross-tenant export rejected");
db.Leads.Add(new Lead { CompanyId = b.Id, LeadName = "TENANT SECRET", Mobile = "9999999999" }); await db.SaveChangesAsync();
var export = await http.GetStringAsync($"/api/companies/{a.Id}/data/export?search=Sibling");
Check(export.Contains("Sibling") && !export.Contains("Batch") && !export.Contains("TENANT SECRET"), "Filtered export has only permitted matching enquiries");
Check(await db.DataExportAudits.CountAsync(x => x.CompanyId == a.Id && x.CreatedBy == owner.Id && x.Kind == "Enquiries") == 1, "Export activity records actor, scope and count");
db.ChangeTracker.Clear(); (await db.LinkCompanyUsers.SingleAsync(x => x.CompanyId == a.Id && x.UserId == owner.Id)).Status = "Inactive"; await db.SaveChangesAsync();
Check((int)(await http.GetAsync($"/api/companies/{a.Id}/data/export")).StatusCode == 403, "Removed membership cannot keep exporting");
Console.WriteLine($"PASS {checks} Feature05 checks. No application database changed.");
if (args.Contains("--serve"))
{
    db.ChangeTracker.Clear(); (await db.LinkCompanyUsers.SingleAsync(x => x.CompanyId == a.Id && x.UserId == owner.Id)).Status = "Active";
    (await db.Courses.SingleAsync(x => x.Id == course.Id)).Status = "Active"; await db.SaveChangesAsync();
    Console.WriteLine("Isolated UI test host: " + url + "/qa");
    await app.WaitForShutdownAsync();
}
await app.StopAsync();

sealed class QaAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var raw = Request.Headers["X-QA-Actor"].ToString();
        if (string.IsNullOrEmpty(raw)) raw = Request.Headers.Authorization.ToString().Replace("Bearer ", "");
        if (!Guid.TryParse(raw, out var actor)) return Task.FromResult(AuthenticateResult.Fail("QA actor required"));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actor.ToString())], "QA")), "QA")));
    }
}
