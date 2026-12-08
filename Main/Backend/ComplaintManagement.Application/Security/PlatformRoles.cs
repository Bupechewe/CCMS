using ComplaintManagement.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Security;

/// <summary>
/// Platform administration is an account role of its own. It is not an organization role and grants nothing
/// inside any organization.
/// </summary>
public static class PlatformRoles
{
    public const string Admin = "PlatformAdmin";

    /// <summary>The ids of the accounts that hold the role, as a query.</summary>
    public static IQueryable<int> AdminUserIds(IApplicationDbContext db) =>
        from membership in db.UserRoles
        join role in db.Roles on membership.RoleId equals role.Id
        where role.Name == Admin
        select membership.UserId;

    public static Task<bool> IsAdminAsync(IApplicationDbContext db, int userId, CancellationToken ct) =>
        AdminUserIds(db).AnyAsync(id => id == userId, ct);
}

/// <summary>Ties an access token to the account's current security stamp.</summary>
public static class SessionVersion
{
    public static string From(string securityStamp) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(securityStamp)));
}
