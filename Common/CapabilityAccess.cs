using FollowUpApi.Domain.Interfaces;

namespace FollowUpApi.Common;

public static class CapabilityAccess
{
    // Always resolve the current membership on the server, never trust JWT/UI role snapshots.
    public static async Task<bool> HasCapabilityAsync(this ICompanyAccessService access,
        Guid companyId, Guid userId, string capability, CancellationToken cancellationToken = default)
    {
        var membership = await access.CheckAccessAsync(companyId, userId, [], cancellationToken);
        return membership.Status == CompanyAccessStatus.Granted && Capabilities.Allows(membership.Role, capability);
    }
}
