using ComplaintManagement.Application.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Notifications;

public static class NotificationPreferences
{
    /// <summary>
    /// A member of the organization is governed by their choices for that organization. Anyone else (a
    /// registered complainant) by their account-level choices. Nothing saved means both channels are on.
    /// </summary>
    public static async Task<(bool Email, bool InApp)> ReadAsync(
        IApplicationDbContext db, int organizationId, int userId, CancellationToken ct)
    {
        var member = await db.OrganizationMemberships.AsNoTracking().AnyAsync(
            m => m.OrganizationId == organizationId && m.UserId == userId && m.IsActive, ct);
        int? scope = member ? organizationId : null;

        var saved = await db.UserNotificationPreferences.AsNoTracking()
            .Where(p => p.OrganizationId == scope && p.UserId == userId)
            .Select(p => new { p.EmailEnabled, p.InAppEnabled })
            .SingleOrDefaultAsync(ct);

        return (saved?.EmailEnabled ?? true, saved?.InAppEnabled ?? true);
    }
}
