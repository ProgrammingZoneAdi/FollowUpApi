using System.Data;
using System.Globalization;
using System.Text.Json;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Reporting;

public sealed record ReportFilter(DateOnly From, DateOnly To, Guid? CourseId = null, Guid? IntakeId = null, Guid? SourceId = null, Guid? CounsellorId = null, string SourceState = "all", string CounsellorState = "all");
public sealed record OutcomeRow(string Metric, Guid Id, Guid LeadId, string Student, DateTime At, long AmountPaise,
    Guid? CourseId, Guid? IntakeId, Guid? SourceId, Guid? CounsellorId, bool AttributionKnown, string Evidence);
public sealed record MetricDefinition(string Key, string Label, string Definition, bool Money = false);
public sealed record OutcomeData(DateTime GeneratedAt, string TimeZone, ReportFilter Filter, List<OutcomeRow> Rows, int CohortCount, int ConvertedCount, decimal? FirstHumanMinutes, int ResponseSample);

public sealed class OutcomeReports(AppDbContext db, ICompanyAccessService access, IConfiguration configuration)
{
    public static readonly MetricDefinition[] Definitions = [
        new("cohort", "Enquiry cohort", "Enquiries created in the selected institute-local date range. Event-time attribution, not current assignment."),
        new("cohort-admitted", "Cohort confirmed admissions", "Distinct enquiries from this cohort with an explicitly confirmed admission as of now. Denominator: enquiry cohort; not Won status."),
        new("uncontacted", "Uncontacted now", "Open enquiries with no recorded manual follow-up. All creation dates; current course/source/assignment. Historical missing activity is not proof no contact happened."),
        new("overdue", "Older overdue now", "Open enquiries whose next action is before today's institute midnight. All creation dates; current attribution. Late today is excluded."),
        new("booked", "Demos booked", "Demo bookings created during the selected period, including later cancellations. One booking, not each reschedule."),
        new("attended", "Demos attended", "Explicit attendance recorded during the period. Attendance without an evidenced timestamp is excluded and shown in legacy unknowns."),
        new("admitted", "Confirmed admissions", "Explicit confirmations during the period. Pending admissions, legacy Won and payment alone never qualify."),
        new("collections", "Collections", "Receipt ledger entries dated in the period, excluding Razorpay test evidence. Manual entries are labelled, not provider verified.", true),
        new("refunds", "Refunds", "Posted refund ledger entries dated in the period. Pending provider refunds are not ledger entries.", true),
        new("net", "Net collections", "Period receipts minus period refunds; can be negative when refunding earlier-period collections.", true),
        new("outstanding", "Outstanding now", "Current fee-account commitments plus charges minus credits and net real receipts, floored at zero per account. All dates; account-creation attribution.", true),
        new("attempted", "Call attempts", "Manual Call follow-ups dated in the period. A dialler launch or automatic acknowledgement is never a call attempt."),
        new("connected", "Explicit connected calls", "Call follow-ups with explicit Connected or Interested outcome. No answer/Busy/Wrong number and legacy unspecified outcomes are not connected."),
        new("legacy-won", "Legacy Won / unverified", "Cohort enquiries marked Won without an explicitly confirmed admission. Not counted as admission or money."),
        new("unknown-attendance", "Attendance date unknown", "Historical Attended records without an attendance snapshot. All dates, unknown historical attribution; never assigned an invented attendance time.")
    ];
    public async Task Permit(Guid tenant, Guid actor, CancellationToken ct)
    {
        var result = await access.CheckAccessAsync(tenant, actor, ["Owner", "Admin"], ct);
        if (result.Status != CompanyAccessStatus.Granted) throw new WorkspaceException(403, "Owner/admin reporting access required.");
    }
    private static bool Matches(ReportFilter f, Guid? course, Guid? intake, Guid? source, Guid? counsellor)
        => (!f.CourseId.HasValue || f.CourseId == course) && (!f.IntakeId.HasValue || f.IntakeId == intake)
        && (!f.SourceId.HasValue || f.SourceId == source) && (!f.CounsellorId.HasValue || f.CounsellorId == counsellor);
    public async Task<OutcomeData> Build(Guid tenant, Guid actor, ReportFilter f, CancellationToken ct)
    {
        await Permit(tenant, actor, ct);
        if (f.To < f.From || f.To.DayNumber - f.From.DayNumber > 366 || f.To == DateOnly.MaxValue)
            throw new WorkspaceException(400, "Choose an inclusive date range of at most 367 days.");
        var now = DateTime.UtcNow; var day = InstituteTime.Window(tenant, configuration, now, db); var zone = TimeZoneInfo.FindSystemTimeZoneById(day.Zone);
        var start = TimeZoneInfo.ConvertTimeToUtc(f.From.ToDateTime(TimeOnly.MinValue), zone);
        var end = TimeZoneInfo.ConvertTimeToUtc(f.To.AddDays(1).ToDateTime(TimeOnly.MinValue), zone);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        // Explicit operational bound: never display a silently truncated total.
        if (await db.Leads.CountAsync(x => x.CompanyId == tenant, ct) > 50000 || await db.FeeEntries.CountAsync(x => x.CompanyId == tenant, ct) > 100000
            || await db.LeadFollowUps.CountAsync(x => x.CompanyId == tenant, ct) > 100000
            || await db.ReportingAttributions.CountAsync(x => x.CompanyId == tenant, ct) > 300000
            || await db.DemoBookings.CountAsync(x => x.CompanyId == tenant, ct) > 100000)
            throw new WorkspaceException(422, "This institute exceeds the pilot reporting limit (50,000 enquiries / 100,000 ledger or activity rows). No partial totals are shown; an aggregate reporting upgrade is required.");
        var leads = await db.Leads.AsNoTracking().Where(x => x.CompanyId == tenant).ToDictionaryAsync(x => x.Id, ct);
        var snapshots = await db.ReportingAttributions.AsNoTracking().Where(x => x.CompanyId == tenant).ToDictionaryAsync(x => (x.Kind, x.EntityId), ct);
        var demos = await db.DemoBookings.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted).ToListAsync(ct);
        var admissions = await db.Admissions.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted && x.State == "Confirmed" && x.ConfirmedOn != null).ToListAsync(ct);
        var fees = await db.FeeAccounts.AsNoTracking().Where(x => x.CompanyId == tenant).ToListAsync(ct);
        var ledger = await db.FeeEntries.AsNoTracking().Where(x => x.CompanyId == tenant && x.Evidence != "Razorpay test").ToListAsync(ct);
        var activity = await db.LeadFollowUps.AsNoTracking().Where(x => x.CompanyId == tenant && !x.IsDeleted).ToListAsync(ct);
        var activitiesByLead = activity.ToLookup(x => x.LeadId);
        var admittedLeads = admissions.Where(x => x.ConfirmedOn <= now).Select(x => x.LeadId).ToHashSet();
        var entriesByAccount = ledger.ToLookup(x => x.FeeAccountId);
        var rows = new List<OutcomeRow>();
        bool Period(DateTime time) => time >= start && time < end && time <= now;
        OutcomeRow? Add(string metric, string kind, Guid entity, Guid leadId, DateTime at, long amount, string evidence, bool current = false)
        {
            if (!leads.TryGetValue(leadId, out var lead)) return null;
            snapshots.TryGetValue((kind, entity), out var s);
            var course = current ? lead.CourseId : s?.CourseId;
            var intake = current ? lead.IntakeId : s?.IntakeId;
            var source = current ? lead.SourceId : s?.SourceId;
            var counsellor = current ? lead.AssignedToUserId : s?.CounsellorId;
            if (!Matches(f, course, intake, source, counsellor)) return null;
            var known = current || s != null;
            if (f.SourceState == "unknown" && known || f.SourceState == "none" && (!known || source != null)
                || f.CounsellorState == "unknown" && known || f.CounsellorState == "none" && (!known || counsellor != null)) return null;
            var row = new OutcomeRow(metric, entity, leadId, lead.LeadName + (lead.IsDeleted ? " [deleted enquiry]" : ""), at, amount,
                course, intake, source, counsellor, current || s != null, evidence);
            rows.Add(row); return row;
        }
        var cohort = new List<OutcomeRow>(); var responseMinutes = new List<double>();
        foreach (var lead in leads.Values.Where(x => !x.IsDeleted))
        {
            if (Period(lead.CreatedOn))
            {
                var row = Add("cohort", "Enquiry", lead.Id, lead.Id, lead.CreatedOn, 0, "Enquiry creation");
                if (row != null)
                {
                    cohort.Add(row);
                    if (admittedLeads.Contains(lead.Id)) rows.Add(row with { Metric = "cohort-admitted", Evidence = "Explicit admission confirmation; cohort attribution" });
                    else if (lead.Status == "Won") rows.Add(row with { Metric = "legacy-won", Evidence = "Won only; not verified admission" });
                    // Timing is available only for prospectively captured interactions, not historical inference.
                    var first = activitiesByLead[lead.Id].Where(a => a.FollowUpDate >= lead.CreatedOn && a.FollowUpDate <= now)
                        .OrderBy(a => a.FollowUpDate).ThenBy(a => a.Id).FirstOrDefault();
                    if (first != null && snapshots.ContainsKey(("Enquiry", lead.Id)) && snapshots.ContainsKey(("Interaction", first.Id)))
                        responseMinutes.Add((first.FollowUpDate - lead.CreatedOn).TotalMinutes);
                }
            }
            if (lead.Status is not ("Won" or "Lost"))
            {
                if (!activitiesByLead[lead.Id].Any()) Add("uncontacted", "", lead.Id, lead.Id, lead.CreatedOn, 0, "No recorded manual activity; current assignment", true);
                if (lead.NextFollowUpDate < day.Start) Add("overdue", "", lead.Id, lead.Id, lead.NextFollowUpDate!.Value, 0, "Before institute-local today; current assignment", true);
            }
        }
        foreach (var demo in demos)
        {
            if (Period(demo.CreatedOn)) Add("booked", "DemoBooked", demo.Id, demo.LeadId, demo.CreatedOn, 0, "Current outcome: " + demo.Outcome);
            if (demo.Outcome == "Attended")
            {
                if (snapshots.TryGetValue(("DemoAttended", demo.Id), out var s)) { if (Period(s.EventAt)) Add("attended", "DemoAttended", demo.Id, demo.LeadId, s.EventAt, 0, "Explicit manual attendance"); }
                else Add("unknown-attendance", "DemoAttended", demo.Id, demo.LeadId, demo.CreatedOn, 0, "Attendance time unknown; displayed time is booking creation only");
            }
        }
        foreach (var admission in admissions.Where(x => Period(x.ConfirmedOn!.Value)))
            Add("admitted", "AdmissionConfirmed", admission.Id, admission.LeadId, admission.ConfirmedOn!.Value, 0, "Explicit admission confirmation, independent of payment");
        foreach (var fee in fees)
        {
            var entries = entriesByAccount[fee.Id].Where(x => x.OccurredAt <= now).ToArray();
            var totals = FinanceManager.Totals(fee, entries);
            if (totals.Outstanding > 0) Add("outstanding", "FeeAccount", fee.Id, fee.LeadId, now, totals.Outstanding, "Ledger balance as of now");
            foreach (var entry in entries.Where(x => Period(x.OccurredAt) && x.Kind is "Receipt" or "Refund"))
            {
                var row = Add(entry.Kind == "Receipt" ? "collections" : "refunds", "Ledger", entry.Id, fee.LeadId, entry.OccurredAt, entry.AmountPaise, entry.Evidence + " · " + entry.Method + " · " + entry.Reference);
                if (row != null) rows.Add(row with { Metric = "net", AmountPaise = entry.Kind == "Refund" ? -entry.AmountPaise : entry.AmountPaise });
            }
        }
        foreach (var interaction in activity.Where(x => Period(x.FollowUpDate) && x.FollowUpType == "Call"))
        {
            var row = Add("attempted", "Interaction", interaction.Id, interaction.LeadId, interaction.FollowUpDate, 0, "Manual call · " + (interaction.Outcome ?? "Outcome unknown"));
            if (row != null && interaction.Outcome is "Connected" or "Interested") rows.Add(row with { Metric = "connected" });
        }
        await tx.CommitAsync(ct);
        return new(now, day.Zone, f, rows, cohort.Count, rows.Count(x => x.Metric == "cohort-admitted"),
            responseMinutes.Count == 0 ? null : Math.Round((decimal)responseMinutes.Average(), 1), responseMinutes.Count);
    }
    public async Task<object> View(Guid tenant, Guid actor, ReportFilter filter, string metric, int page, CancellationToken ct)
    {
        if (!Definitions.Any(x => x.Key == metric)) throw new WorkspaceException(400, "Unknown report metric.");
        var data = await Build(tenant, actor, filter, ct);
        var selected = data.Rows.Where(x => x.Metric == metric).OrderByDescending(x => x.At).ThenBy(x => x.Id).ToArray();
        page = Math.Clamp(page, 1, 100000);
        var sources = await db.LeadSources.AsNoTracking().Where(x => x.CompanyId == tenant).ToDictionaryAsync(x => x.Id, x => x.SourceName, ct);
        var users = await (from member in db.LinkCompanyUsers where member.CompanyId == tenant join user in db.AppUsers on member.UserId equals user.Id select new { user.Id, user.Name }).Distinct().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        object[] Groups(bool source) => data.Rows.Where(x => x.Metric is "cohort" or "cohort-admitted").GroupBy(x => new { x.AttributionKnown, Id = source ? x.SourceId : x.CounsellorId }).Select(g => (object)new {
            id = g.Key.Id, known = g.Key.AttributionKnown,
            name = !g.Key.AttributionKnown ? "Historical attribution unknown" : g.Key.Id == null ? "Unassigned / not specified" : (source ? sources : users).GetValueOrDefault(g.Key.Id.Value, "Archived identity"),
            enquiries = g.Count(x => x.Metric == "cohort"), admissions = g.Count(x => x.Metric == "cohort-admitted") }).ToArray();
        return new { data.GeneratedAt, data.TimeZone, data.Filter,
            metrics = Definitions.Select(d => new { d.Key, d.Label, d.Definition, d.Money, count = data.Rows.Count(x => x.Metric == d.Key), value = d.Money ? data.Rows.Where(x => x.Metric == d.Key).Sum(x => x.AmountPaise) : data.Rows.Count(x => x.Metric == d.Key) }),
            cohort = new { denominator = data.CohortCount, admitted = data.ConvertedCount, rate = data.CohortCount == 0 ? (decimal?)null : Math.Round(data.ConvertedCount * 100m / data.CohortCount, 2) },
            firstHuman = new { minutes = data.FirstHumanMinutes, sample = data.ResponseSample, denominator = data.CohortCount, definition = "Average minutes to first recorded manual follow-up, including unsuccessful attempts. Only prospectively evidenced timings. Automatic acknowledgement is excluded; missing history is unavailable, not zero." },
            costPerAdmission = (decimal?)null, costDefinition = "Unavailable: no audited campaign spend/attribution dataset configured.",
            sources = Groups(true), counsellors = Groups(false), metric, page, pageSize = 50, total = selected.Length, rows = selected.Skip((page - 1) * 50).Take(50),
            attribution = "Event-time source/counsellor snapshots start with Feature 13. Missing snapshots are unknown and excluded by specific attribution filters. Operational queues use current assignment. Names are current display labels; IDs remain stable.",
            options = new { courses = await db.Courses.Where(x => x.CompanyId == tenant).Select(x => new { x.Id, name = x.CourseName }).ToListAsync(ct), intakes = await db.CourseIntakes.Where(x => x.CompanyId == tenant).Select(x => new { x.Id, x.Name, x.CourseId }).ToListAsync(ct), sources = sources.Select(x => new { id = x.Key, name = x.Value }), counsellors = users.Select(x => new { id = x.Key, name = x.Value }) } };
    }
    public async Task<string> Export(Guid tenant, Guid actor, ReportFilter filter, string metric, CancellationToken ct)
    {
        await Permit(tenant, actor, ct);
        if (!await access.HasCapabilityAsync(tenant, actor, "enquiries.export", ct)) throw new WorkspaceException(403, "Export permission required.");
        if (!Definitions.Any(x => x.Key == metric)) throw new WorkspaceException(400, "Unknown metric.");
        var data = await Build(tenant, actor, filter, ct); var rows = data.Rows.Where(x => x.Metric == metric).ToArray();
        db.DataExportAudits.Add(new() { CompanyId = tenant, CreatedBy = actor, Kind = "OutcomeReport", RecordCount = rows.Length, FiltersJson = JsonSerializer.Serialize(new { filter, metric, data.GeneratedAt }) });
        await db.SaveChangesAsync(ct);
        static string Cell(string value) => Features.DataTransfer.TabularFiles.Cell(value);
        return "Metric,RecordId,EnquiryId,Student,TimestampUTC,AmountPaise,AttributionKnown,SourceId,CounsellorId,Evidence\r\n" + string.Join("\r\n", rows.Select(r => string.Join(",", new[] { r.Metric, r.Id.ToString(), r.LeadId.ToString(), r.Student, r.At.ToString("O"), r.AmountPaise.ToString(CultureInfo.InvariantCulture), r.AttributionKnown.ToString(), r.SourceId?.ToString() ?? "", r.CounsellorId?.ToString() ?? "", r.Evidence }.Select(Cell))));
    }
}
