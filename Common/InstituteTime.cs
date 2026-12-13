namespace FollowUpApi.Common;

public static class InstituteTime
{
    public const string DefaultZone = "Asia/Kolkata";

    public static (DateTime Start, DateTime End, DateTime LocalDate, string Zone) Window(
        Guid companyId, IConfiguration? configuration, DateTime utcNow, FollowUpApi.DataContext.AppDbContext? db = null)
    {
        var saved = db == null ? null : db.Companies.Where(x => x.Id == companyId && !x.IsDeleted).Select(x => x.TimeZone).SingleOrDefault();
        var id = saved ?? configuration?[$"Institutes:TimeZones:{companyId}"]
            ?? configuration?["Institutes:DefaultTimeZone"] ?? DefaultZone;
        var zone = TimeZoneInfo.FindSystemTimeZoneById(id);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utcNow, zone).Date;
        return (TimeZoneInfo.ConvertTimeToUtc(local, zone),
            TimeZoneInfo.ConvertTimeToUtc(local.AddDays(1), zone), local, id);
    }
}
