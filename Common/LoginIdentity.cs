namespace FollowUpApi.Common;

// Global account identities, not student/guardian contact identities. Default phone region: IN.
// Deleted/inactive accounts retain their reservation; reactivation reuses the same account.
public static class LoginIdentity
{
    public static string Email(string? value) => (value ?? "").Trim().ToLowerInvariant();
    public static string Mobile(string? value)
    {
        var digits = new string((value ?? "").Where(c => c is >= '0' and <= '9').ToArray());
        if (digits.StartsWith("00")) digits = digits[2..];
        return digits.Length == 10 ? "91" + digits : digits;
    }
    public const string EmailSql = "NULLIF(lower(btrim(\"Email\")), '')";
    public const string MobileSql = "followup_login_mobile(\"Mobile\")";
}
