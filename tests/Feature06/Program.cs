using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Managers;
using FollowUpApi.Features.Workspace;
using FollowUpApi.Features.Leads;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;

int checks = 0;
void Check(bool yes, string label) { if (!yes) throw new Exception(label); checks++; Console.WriteLine("PASS " + label); }
JsonElement Json(object value) => JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
async Task Reject(Func<Task<object>> action, int status, string label) { try { await action(); } catch (WorkspaceException e) when (e.Status == status) { Check(true, label); return; } throw new Exception(label); }
var config = new ConfigurationBuilder().AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe").AddEnvironmentVariables().Build();
var midnight = new DateTime(2026, 12, 3, 18, 30, 0, DateTimeKind.Utc);
var day = InstituteTime.Window(Guid.NewGuid(), config, midnight);
var fixtures = new[] { new Lead { NextFollowUpDate = midnight.AddSeconds(-1) }, new Lead { NextFollowUpDate = midnight.AddMinutes(1) }, new Lead { NextFollowUpDate = null }, new Lead { Status = "Won", NextFollowUpDate = midnight.AddDays(-1) } }.AsQueryable();
Check(WorkspaceManager.Queue(fixtures, "overdue", midnight, day.Start, day.End).Count() == 1, "IST midnight older-overdue boundary excludes closed leads");
Check(WorkspaceManager.Queue(fixtures, "late-today", midnight, day.Start, day.End).Count() == 0, "IST midnight late-today starts empty");
Check(WorkspaceManager.Queue(fixtures, "due-now", midnight, day.Start, day.End).Count() == 1, "Due now means next 15 minutes");
Check(WorkspaceManager.Queue(fixtures, "needs-scheduling", midnight, day.Start, day.End).Count() == 1, "Open unscheduled records actionable");
if (!args.Contains("--database")) { Console.WriteLine($"PASS {checks} rule checks; database not requested."); return; }
var cs = new NpgsqlConnectionStringBuilder(config.GetConnectionString("DefaultConnection"));
if (cs.Host is not ("localhost" or "127.0.0.1" or "::1")) throw new Exception("Only local isolated QA is allowed.");
cs.Database = "postgres"; var name = "followup_feature06_qa_" + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
await using (var admin = new NpgsqlConnection(cs.ConnectionString)) { await admin.OpenAsync(); await using var cmd = new NpgsqlCommand("CREATE DATABASE \"" + name + "\"", admin); await cmd.ExecuteNonQueryAsync(); }
cs.Database = name; Console.WriteLine("Retained QA database: " + name);
var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(cs.ConnectionString).Options;
await using var db = new AppDbContext(options); await db.Database.MigrateAsync();
Check(!(await db.Database.GetPendingMigrationsAsync()).Any(), "Workspace migration applies");
var a = new Company { CompanyName = "QA Workspace" }; var b = new Company { CompanyName = "Other institute" };
var owner = new AppUser { Name = "QA owner", Email = "owner6@example.invalid", Mobile = "9991000000" };
var staff = new AppUser { Name = "QA counsellor", Email = "staff6@example.invalid", Mobile = "9991000001" };
var other = new AppUser { Name = "QA other", Email = "other6@example.invalid", Mobile = "9991000002" };
db.AddRange(a, b, owner, staff, other);
db.AddRange(new LinkCompanyUser { CompanyId = a.Id, UserId = owner.Id, Role = "Owner" }, new LinkCompanyUser { CompanyId = a.Id, UserId = staff.Id, Role = "Counsellor" }, new LinkCompanyUser { CompanyId = a.Id, UserId = other.Id, Role = "Staff" });
var now = DateTime.UtcNow; var today = InstituteTime.Window(a.Id, config, now);
var own = new Lead { CompanyId = a.Id, LeadName = "Assigned student", Mobile = "9876543210", AssignedToUserId = staff.Id, NextFollowUpDate = today.Start.AddDays(-1) };
var hidden = new Lead { CompanyId = a.Id, LeadName = "Hidden student", Mobile = "9876543211", AssignedToUserId = other.Id };
var unassigned = new Lead { CompanyId = a.Id, LeadName = "Unassigned", Mobile = "9876543212" };
db.AddRange(own, hidden, unassigned); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
WorkspaceManager Manager(AppDbContext context) => new(context, new CompanyAccessService(context), new FollowUpManager(context, new CompanyAccessService(context), NullLogger<FollowUpManager>.Instance, config), config);
var m = Manager(db);
foreach (var queue in WorkspaceManager.Queues.Where(q => q != "unassigned"))
{
    var data = Json(await m.Today(a.Id, staff.Id, queue, 1, null, default));
    Check(data.GetProperty("counts").GetProperty(queue).GetInt32() == data.GetProperty("rows").GetArrayLength(), queue + " count/list agreement");
    Check(data.GetProperty("rows").EnumerateArray().All(r => r.GetProperty("id").GetGuid() == own.Id), queue + " assigned-only list");
}
await Reject(() => m.Today(a.Id, staff.Id, "unassigned", 1, null, default), 403, "Unassigned manager-only");
Check(Json(await m.Today(a.Id, owner.Id, "unassigned", 1, null, default)).GetProperty("rows").GetArrayLength() == 1, "Manager sees unassigned work");
await Reject(() => m.Today(b.Id, staff.Id, "new", 1, null, default), 403, "Tenant isolation");
await Reject(() => m.Timeline(a.Id, staff.Id, hidden.Id, 1, null, default), 404, "Hidden enquiry timeline cannot be opened by ID");
await Reject(() => m.Contact(a.Id, staff.Id, hidden.Id, default), 404, "Contact shortcuts respect assigned-only access");
await Reject(() => m.Contact(b.Id, owner.Id, own.Id, default), 403, "Contact shortcuts respect tenant access");
var request = new OutcomeRequest(Guid.NewGuid(), own.CreatedOn, "No answer", "Call", "Rang, no answer", DateTimeOffset.UtcNow.AddHours(2));
await Reject(() => m.Record(a.Id, staff.Id, own.Id, request with { NextAction = null }, default), 400, "Open outcome requires next action");
var result = Json(await m.Record(a.Id, staff.Id, own.Id, request, default));
db.ChangeTracker.Clear(); var current = await db.Leads.SingleAsync(x => x.Id == own.Id);
Check(current.Status == "New" && current.NextFollowUpDate > now, "No answer never becomes Connected");
Check(await db.LeadFollowUps.CountAsync() == 1, "One manual interaction written");
Check(Json(await m.Record(a.Id, staff.Id, own.Id, request, default)).GetProperty("replayed").GetBoolean(), "Identical retry returns original success");
Check(await db.LeadFollowUps.CountAsync() == 1, "Retry does not duplicate history");
await Reject(() => m.Record(a.Id, staff.Id, own.Id, request with { Note = "Changed retry" }, default), 409, "Reused key with altered data rejected");
await Reject(() => m.Record(a.Id, staff.Id, own.Id, request with { RequestKey = Guid.NewGuid() }, default), 409, "Stale draft rejected");
await Reject(() => m.Record(a.Id, staff.Id, hidden.Id, request with { RequestKey = Guid.NewGuid() }, default), 404, "Cannot write another counsellor enquiry");
var concurrent = request with { RequestKey = Guid.NewGuid(), ExpectedUpdatedOn = current.UpdatedOn!.Value, Outcome = "Interested", Note = "Discussed course" };
await using (var db2 = new AppDbContext(options)) await using (var db3 = new AppDbContext(options))
    await Task.WhenAll(Manager(db2).Record(a.Id, staff.Id, own.Id, concurrent, default), Manager(db3).Record(a.Id, staff.Id, own.Id, concurrent, default));
db.ChangeTracker.Clear(); Check(await db.LeadFollowUps.CountAsync() == 2, "Simultaneous duplicate submissions produce one interaction");
Check((await db.Leads.SingleAsync(x => x.Id == own.Id)).Status == "Follow-up", "Interested transition and scheduling atomic");
var lm = new LeadManager(db, new CompanyAccessService(db), NullLogger<LeadManager>.Instance, config);
var assignment = await lm.AssignLeadAsync(a.Id, own.Id, owner.Id, new AssignLeadRequest { AssignedToUserId = owner.Id });
Check(assignment.Success && await db.LeadAssignmentEvents.CountAsync() == 1, "Legacy assignment API records audit atomically");
await Reject(() => m.Timeline(a.Id, staff.Id, own.Id, 1, null, default), 404, "Reassigned counsellor loses access");
var timeline = Json(await m.Timeline(a.Id, owner.Id, own.Id, 1, null, default));
Check(timeline.GetProperty("rows").EnumerateArray().Any(x => x.GetProperty("kind").GetString() == "Assignment"), "Unified timeline includes assignment");
Check(timeline.GetProperty("rows").EnumerateArray().Any(x => x.GetProperty("kind").GetString() == "Status"), "Unified timeline includes status history");
Check(timeline.GetProperty("rows").EnumerateArray().Any(x => x.GetProperty("origin").GetString()!.Contains("not provider verified")), "Manual outcome origin honest");
for (var i = 0; i < 25; i++) db.LeadStatusHistories.Add(new LeadStatusHistory { CompanyId = a.Id, LeadId = own.Id, NewStatus = "New", Remarks = "Legacy event " + i, CreatedBy = owner.Id });
await db.SaveChangesAsync();
var first = Json(await m.Timeline(a.Id, owner.Id, own.Id, 1, null, default));
var second = Json(await m.Timeline(a.Id, owner.Id, own.Id, 2, first.GetProperty("before").GetDateTimeOffset(), default));
Check(first.GetProperty("rows").GetArrayLength() == 20 && second.GetProperty("rows").GetArrayLength() > 0, "Timeline paginates combined history");
var firstIds = first.GetProperty("rows").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToHashSet();
Check(second.GetProperty("rows").EnumerateArray().All(x => !firstIds.Contains(x.GetProperty("id").GetGuid())), "Timeline stable page order has no duplicate events");
db.ChangeTracker.Clear(); current = await db.Leads.SingleAsync(x => x.Id == own.Id);
await m.Record(a.Id, owner.Id, own.Id, request with { RequestKey = Guid.NewGuid(), ExpectedUpdatedOn = current.UpdatedOn!.Value, Outcome = "Won", NextAction = null }, default);
Check((await db.Leads.SingleAsync(x => x.Id == own.Id)).NextFollowUpDate == null, "Won clears next action");
Check(Json(await m.Today(a.Id, owner.Id, "overdue", 1, null, default)).GetProperty("counts").GetProperty("overdue").GetInt32() == 0, "Saved outcome updates queue counts");
Console.WriteLine($"PASS {checks} Feature06 checks. Application database untouched.");
