using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Platform;

public static class PlatformAdminAccounts
{
    /// <summary>Administrators who can sign in: they hold the role, are not suspended and are verified.</summary>
    public static IQueryable<User> Active(IApplicationDbContext db) => db.Users.Where(u =>
        u.IsActive && u.EmailConfirmed && PlatformRoles.AdminUserIds(db).Contains(u.Id));

    /// <summary>Gives the account the platform role. The caller saves.</summary>
    public static async Task GrantAsync(IApplicationDbContext db, int userId, CancellationToken ct)
    {
        var role = await db.Roles.SingleOrDefaultAsync(r => r.Name == PlatformRoles.Admin, ct);
        if (role is null)
        {
            role = new IdentityRole<int>(PlatformRoles.Admin)
            {
                NormalizedName = PlatformRoles.Admin.ToUpperInvariant(),
                ConcurrencyStamp = Guid.NewGuid().ToString()
            };
            db.Roles.Add(role);
            await db.SaveChangesAsync(ct);
        }

        db.UserRoles.Add(new IdentityUserRole<int> { UserId = userId, RoleId = role.Id });
    }
}
