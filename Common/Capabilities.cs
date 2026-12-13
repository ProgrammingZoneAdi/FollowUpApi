namespace FollowUpApi.Common;

public static class Capabilities
{
    public static readonly string[] StaffRoles = ["Owner", "Admin"];
    public static readonly string[] Names = ["enquiries.import", "enquiries.export", "contacts.merge", "contacts.edit",
        "finance.collect", "finance.adjust", "integrations.manage", "team.manage"];

    public static bool Allows(string? role, string capability) => Names.Contains(capability) &&
        (string.Equals(role, "Owner", StringComparison.OrdinalIgnoreCase)
        || (string.Equals(role, "Admin", StringComparison.OrdinalIgnoreCase)
            && capability is "enquiries.import" or "enquiries.export" or "contacts.edit" or "finance.collect" or "team.manage"));
}
