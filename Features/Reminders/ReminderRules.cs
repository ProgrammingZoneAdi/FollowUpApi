using FollowUpApi.DataContext.Entities;

namespace FollowUpApi.Features.Reminders;

public static class ReminderRules
{
    public static DateTime NextOpen(DateTime utc, string zoneId, ReminderSettings settings)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), zone);
        for (var day = 0; day < 8; day++)
        {
            var date = local.Date.AddDays(day);
            if ((settings.DaysMask & (1 << (int)date.DayOfWeek)) == 0) continue;
            var start = date.AddHours(settings.StartHour);
            var end = date.AddHours(settings.EndHour);
            var candidate = day == 0 && local > start ? local : start;
            if (candidate >= end) continue;
            // A daylight-saving gap advances to the first real minute, never backwards.
            while (zone.IsInvalidTime(candidate)) candidate = candidate.AddMinutes(1);
            if (candidate >= end) continue;
            return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(candidate, DateTimeKind.Unspecified), zone);
        }
        throw new InvalidOperationException("Reminder working hours have no available day.");
    }

    public static string? Validate(ReminderSettings s) => s.StartHour < 0 || s.EndHour > 24 || s.StartHour >= s.EndHour
        || s.DaysMask is < 1 or > 127 || s.DemoLeadMinutes is < 0 or > 1440 || s.EscalateAfterMinutes is < 15 or > 10080
        ? "Choose non-overnight working hours, at least one day, demo lead 0–1440 minutes and escalation 15–10080 minutes." : null;
}
