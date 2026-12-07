using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Accounts;

public sealed record AccountMembership(int Id, string Name, string Slug, bool AllowRegisteredSubmissions,
    DateTimeOffset? SetupCompletedAt, string Role, DateTime JoinedAt, string[] Permissions);

/// <summary>The active organization memberships of an account, with the permissions each role grants.</summary>
public static class AccountMemberships
{
    public static async Task<AccountMembership[]> ReadAsync(int userId, IApplicationDbContext db, CancellationToken ct)
    {
        var rows = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive && m.Organization.IsActive)
            .OrderBy(m => m.Organization.Name).ThenBy(m => m.OrganizationId)
            .Select(m => new
            {
                m.Organization.Id, m.Organization.Name, m.Organization.Slug,
                m.Organization.AllowRegisteredSubmissions, m.Organization.SetupCompletedAt, m.Role, m.JoinedAt
            })
            .ToListAsync(ct);

        return rows.Select(m => new AccountMembership(
            m.Id, m.Name, m.Slug, m.AllowRegisteredSubmissions, m.SetupCompletedAt, m.Role, m.JoinedAt,
            Enum.GetValues<OrganizationPermission>()
                .Where(permission => OrganizationRolePermissions.HasPermission(m.Role, permission))
                .Select(permission => permission.ToString()).ToArray())).ToArray();
    }
}
