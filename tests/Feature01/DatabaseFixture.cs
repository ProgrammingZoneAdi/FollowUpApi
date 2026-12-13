using FollowUpApi.DataContext;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using System.Text.Json;

// Opt-in fixture only: never part of the HTTP application or production deployment.
internal static class DatabaseFixture
{
    public static async Task Run(string[] args)
    {
        if (Environment.GetEnvironmentVariable("ALLOW_QA_COMPANY") != "yes" || args.Length != 3)
            throw new InvalidOperationException("Fixture needs opt-in plus mode, QA company ID and QA lead ID.");
        var companyId = Guid.Parse(args[1]);
        var leadId = Guid.Parse(args[2]);
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json"), optional: true)
            .AddUserSecrets("5d06961b-783b-42b0-b2a0-5e94abf03cfe")
            .AddEnvironmentVariables().Build();
        var connection = configuration.GetConnectionString("DefaultConnection");
        var settings = new NpgsqlConnectionStringBuilder(connection);
        if (settings.Host is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException("Fixture permits local PostgreSQL only.");
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        var company = await db.Companies.SingleAsync(item => item.Id == companyId);
        var lead = await db.Leads.SingleAsync(item => item.CompanyId == companyId && item.Id == leadId && !item.IsDeleted);
        if (!company.CompanyName.StartsWith("QA audit ") || !company.Email.EndsWith("@example.invalid")
            || !lead.LeadName.StartsWith("QA "))
            throw new InvalidOperationException("Fixture refuses non-QA records.");
        if (args[0] == "seed-overdue")
        {
            lead.NextFollowUpDate = DateTime.UtcNow.AddDays(-2);
            lead.UpdatedOn = DateTime.UtcNow;
            await db.SaveChangesAsync();
            Console.WriteLine("PASS seeded overdue fixture in isolated QA tenant");
        }
        else if (args[0] == "history")
        {
            var history = await db.LeadStatusHistories.AsNoTracking()
                .Where(item => item.CompanyId == companyId && item.LeadId == leadId)
                .OrderBy(item => item.CreatedOn).ToListAsync();
            for (var index = 1; index < history.Count; index++)
                if (history[index].OldStatus != history[index - 1].NewStatus)
                    throw new Exception("History chain is inconsistent");
            if (history.Count == 0 || history[^1].NewStatus != lead.Status)
                throw new Exception("History disagrees with current status");
            Console.WriteLine(JsonSerializer.Serialize(new { history_count = history.Count }));
        }
        else throw new ArgumentException("Unknown fixture operation");
    }
}
