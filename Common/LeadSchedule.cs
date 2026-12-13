namespace FollowUpApi.Common;

// Selecting a date is a new commitment; retaining an existing overdue date is not.
public static class LeadSchedule
{
    // PostgreSQL timestamps have microsecond precision; JSON may contain extra .NET ticks.
    public static bool VersionMatches(DateTime expected, DateTime actual) => expected.Ticks / 10 == actual.Ticks / 10;

    public static string? Validate(string oldStatus, string status, DateTime? next,
        bool selectingSchedule, DateTime now)
    {
        if (status is "Won" or "Lost")
            return next.HasValue && selectingSchedule ? "Closed leads cannot have a next follow-up date" : null;
        if (selectingSchedule && next.HasValue && next.Value <= now)
            return "Next follow-up must be in the future. Choose a new date and time.";
        if (status == "Follow-up" && (oldStatus != status || selectingSchedule)
            && (!next.HasValue || next.Value <= now))
            return "Entering Follow-up requires a future next follow-up date.";
        return null;
    }

    public static DateTime? Resolve(string status, DateTime? existing, DateTime? selected, bool selecting)
        => status is "Won" or "Lost" ? null : selecting ? selected : existing;
}
