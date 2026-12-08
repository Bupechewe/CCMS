using ComplaintManagement.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Security;

public static class OrganizationAccess
{
    /// <summary>Whether an active, verified member of an active organization holds the permission now.</summary>
    public static async Task<bool> HasPermissionAsync(IApplicationDbContext db, int organizationId, int userId,
        OrganizationPermission permission, CancellationToken ct)
    {
        var role = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
                m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => m.Role).SingleOrDefaultAsync(ct);
        return OrganizationRolePermissions.HasPermission(role, permission);
    }
}
