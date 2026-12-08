using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Notifications;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.LiveUpdates;

/// <summary>What a live connection may hear, decided on the server from current data.</summary>
internal static class LiveAccess
{
    /// <summary>The same test the API applies to a token on every request, plus its expiry.</summary>
    public static async Task<bool> SessionIsValidAsync(
        IApplicationDbContext db, LiveConnection connection, CancellationToken ct)
    {
        if (connection.ExpiresAt <= DateTime.UtcNow) return false;
        if (connection.SessionFamily is { } family &&
            await db.RefreshTokens.AnyAsync(t => t.FamilyId == family && t.RevokedAt != null, ct))
            return false;
        var stamp = await db.Users.AsNoTracking()
            .Where(u => u.Id == connection.UserId && u.IsActive && u.EmailConfirmed)
            .Select(u => u.SecurityStamp)
            .SingleOrDefaultAsync(ct);
        return stamp is not null && string.Equals(AccountSession.GetVersion(stamp), connection.SessionVersion, StringComparison.Ordinal);
    }

    // Staff only. A complainant must not learn that something happened that they cannot see, such as an
    // internal note; their own inbox tells them about the things they can.
    public static async Task<bool> MayFollowComplaintAsync(
        IApplicationDbContext db, int userId, int organizationId, int complaintId, CancellationToken ct) =>
        await ComplaintVisibility.AudienceAsync(db, organizationId, complaintId, userId, ct) == ComplaintAudience.Staff;

    /// <summary>The organization-wide queue. Handlers hear about their own assignments on their account group.</summary>
    public static async Task<bool> MayFollowQueueAsync(
        IApplicationDbContext db, int userId, int organizationId, CancellationToken ct)
    {
        var role = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
                m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);
        return role is not null &&
            OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewOrganizationComplaints);
    }
}
