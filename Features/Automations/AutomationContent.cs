using System.Globalization;
using System.Text.Json;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Features.Finance;
using FollowUpApi.Features.WhatsApp;
using FollowUpApi.Features.Workspace;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Features.Automations;

public sealed class AutomationContent(AppDbContext db)
{
    public static TemplateBinding Binding(AutomationRule r) => new(JsonSerializer.Deserialize<string[]>(r.BodyBindingsJson) ?? [], r.UrlBinding, r.BrochureUrl == "" ? "" : "BrochureUrl");
    public static void Configuration(WhatsAppAccount a, AutomationRule r)
    {
        var definition = TemplateComponents.Definition(a, r.Template, r.Language, r.Purpose);
        var values = TemplateComponents.Fields.ToDictionary(x => x, _ => "Example");
        values["BrochureUrl"] = r.BrochureUrl;
        // Validate button prefix using a non-deliverable schema sample only; actual URLs come from the ledger.
        foreach (var c in definition.GetProperty("components").EnumerateArray())
            if (c.GetProperty("type").GetString() == "BUTTONS") foreach (var b in c.GetProperty("buttons").EnumerateArray())
                if (b.TryGetProperty("url", out var u) && r.UrlBinding != "") values[r.UrlBinding] = u.GetString()!.Replace("{{1}}", "schema-validation");
        TemplateComponents.Render(definition, Binding(r), values);
        if (r.BrochureUrl != "" && (r.CourseId == null || !TemplateComponents.PublicHttps(r.BrochureUrl))) throw new WorkspaceException(400, "Approve a public HTTPS brochure on a course-specific rule.");
        if (r.Flow is not ("Demo" or "NoShow") && Binding(r).Body.Any(x => x is "DemoTime" or "DemoLocation")) throw new WorkspaceException(400, "Appointment fields require a demo workflow.");
        if (r.Flow != "FeeDue" && (Binding(r).Body.Any(x => x is "Amount" or "PaymentUrl") || r.UrlBinding == "PaymentUrl")) throw new WorkspaceException(400, "Payment fields require the fee workflow.");
    }
    public async Task<RenderedTemplate> Render(AutomationRule r, AutomationRun run, WhatsAppAccount a, CancellationToken ct)
    {
        var lead = await db.Leads.SingleAsync(x => x.CompanyId == r.CompanyId && x.Id == run.LeadId && !x.IsDeleted, ct);
        var values = new Dictionary<string, string> { ["Student"] = lead.LeadName, ["BrochureUrl"] = r.BrochureUrl,
            ["Course"] = await db.Courses.Where(x => x.CompanyId == r.CompanyId && x.Id == lead.CourseId && !x.IsDeleted).Select(x => x.CourseName).SingleOrDefaultAsync(ct) ?? "" };
        if (r.Flow is "Demo" or "NoShow")
        {
            var d = await db.DemoBookings.SingleAsync(x => x.CompanyId == r.CompanyId && x.LeadId == lead.Id && x.Id == run.SourceId && x.Version == run.SourceVersion, ct);
            values["DemoTime"] = TimeZoneInfo.ConvertTimeFromUtc(d.StartsAt, TimeZoneInfo.FindSystemTimeZoneById(r.TimeZone)).ToString("dd MMM yyyy, hh:mm tt", CultureInfo.InvariantCulture) + " (" + r.TimeZone + ")";
            values["DemoLocation"] = d.Location;
        }
        if (r.Flow == "FeeDue")
        {
            var f = await db.FeeAccounts.SingleAsync(x => x.CompanyId == r.CompanyId && x.Id == run.SourceId && x.LeadId == lead.Id && x.Version == run.SourceVersion, ct);
            var entries = await db.FeeEntries.Where(x => x.CompanyId == r.CompanyId && x.FeeAccountId == f.Id && (a.TestMode ? x.Mode == "test" : x.Mode != "test")).ToListAsync(ct);
            var totals = FinanceManager.Totals(f, entries);
            var amount = r.FeeTarget == "Deposit" ? Math.Min(totals.Outstanding, Math.Max(0, f.DepositPaise - totals.DepositReceived)) : totals.Outstanding;
            values["Amount"] = "INR " + (amount / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            var mode = a.TestMode ? "test" : "live";
            values["PaymentUrl"] = await db.FeeLinks.Where(x => x.CompanyId == r.CompanyId && x.FeeAccountId == f.Id && x.Mode == mode && x.State == "Ready" && x.AmountPaise == amount && x.ProviderId != "").OrderByDescending(x => x.CreatedOn).Select(x => x.Url).FirstOrDefaultAsync(ct) ?? "";
        }
        return TemplateComponents.Render(TemplateComponents.Definition(a, r.Template, r.Language, r.Purpose), Binding(r), values);
    }
}
