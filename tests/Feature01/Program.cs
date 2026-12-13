using FollowUpApi.Common;
using Microsoft.Extensions.Configuration;

if (args.Length > 0)
{
    await DatabaseFixture.Run(args);
    return;
}

var count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
    count++;
}
var now = new DateTime(2026, 12, 1, 18, 29, 59, DateTimeKind.Utc);
var past = now.AddDays(-2);
var future = now.AddHours(1);
Check(LeadSchedule.Validate("Won", "Follow-up", null, false, now) != null, "Reopen requires schedule");
Check(LeadSchedule.Validate("Lost", "Follow-up", past, true, now) != null, "Reopen rejects overdue");
Check(LeadSchedule.Validate("Won", "Follow-up", future, true, now) == null, "Reopen accepts future");
Check(LeadSchedule.Validate("New", "New", past, true, now) != null, "Creation rejects past schedule");
Check(LeadSchedule.Validate("Follow-up", "Follow-up", past, false, now) == null, "Existing overdue is valid");
Check(LeadSchedule.Validate("Follow-up", "Follow-up", now, true, now) != null, "New schedule strictly future");
Check(LeadSchedule.Resolve("Won", future, null, false) == null, "Won clears scheduling");
Check(LeadSchedule.Resolve("Lost", future, null, false) == null, "Lost clears scheduling");
Check(LeadSchedule.Resolve("Contacted", past, null, false) == past, "Ordinary status edit retains overdue");
Check(LeadSchedule.VersionMatches(now.AddTicks(3), now), "Versions use database microsecond precision");
Check(!LeadSchedule.VersionMatches(now.AddTicks(10), now), "Different versions rejected");
Check(DatabaseConflict.IsConcurrentWrite(new InvalidOperationException("wrapped",
    new Microsoft.EntityFrameworkCore.DbUpdateException("save",
    new Npgsql.PostgresException("conflict", "ERROR", "ERROR", "40001")))), "Wrapped serialization failure maps to conflict");
Check(!DatabaseConflict.IsConcurrentWrite(new InvalidOperationException("unrelated")), "Unrelated failures are not reported as conflicts");
var before = InstituteTime.Window(Guid.NewGuid(), null, now);
var after = InstituteTime.Window(Guid.NewGuid(), null, now.AddSeconds(1));
Check(before.LocalDate.Day == 1 && after.LocalDate.Day == 2, "IST midnight changes local day");
Check(before.End == after.Start && after.Start.Hour == 18 && after.Start.Minute == 30, "Adjacent UTC day boundaries");
Check(now >= before.Start && now < before.End && now < after.Start, "Today becomes overdue at IST midnight");
var dst = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
    ["Institutes:DefaultTimeZone"] = "America/New_York"
}).Build();
var spring = InstituteTime.Window(Guid.NewGuid(), dst, new DateTime(2026, 3, 8, 12, 0, 0, DateTimeKind.Utc));
Check((spring.End - spring.Start).TotalHours == 23, "Calendar day handles DST without 24-hour assumption");
var valid = new Dictionary<string, string?> {
    ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=isolated_test",
    ["Cors:AllowedOrigins:0"] = "https://crm.example.com",
    ["AllowedHosts"] = "api.example.com",
    ["Reminders:KeyRingPath"] = "C:/protected/qa-keyring",
    ["DataProtection:CertificateThumbprint"] = "QA-CONFIG-VALIDATION-ONLY"
};
RuntimeConfiguration.Validate(new ConfigurationBuilder().AddInMemoryCollection(valid).Build(), false);
Check(true, "Explicit production configuration accepted");
foreach (var origin in new[] { "http://example.com", "https://localhost", "*", "https://example.com/path", "https://example.com/" })
{
    valid["Cors:AllowedOrigins:0"] = origin;
    try { RuntimeConfiguration.Validate(new ConfigurationBuilder().AddInMemoryCollection(valid).Build(), false); throw new Exception("Accepted bad origin"); }
    catch (InvalidOperationException) { Check(true, "Reject invalid production origin " + origin); }
}
Console.WriteLine($"PASS {count} Feature01 rule/configuration checks.");
