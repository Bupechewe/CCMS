using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Notifications;

public static class NotificationChannelRouter
{
    /// <summary>
    /// Queues enabled notification channels in the caller's
    /// existing database transaction.
    /// Does not save changes or commit.
    /// </summary>
    public static async Task QueueAsync(
        IApplicationDbContext db,
        int organizationId,
        int complaintId,
        int recipientUserId,
        string eventType,
        string deduplicationKey,
        CancellationToken ct)
    {
        if (organizationId <= 0 ||
            complaintId <= 0 ||
            recipientUserId <= 0 ||
            string.IsNullOrWhiteSpace(eventType) ||
            string.IsNullOrWhiteSpace(deduplicationKey))
        {
            throw new ArgumentException(
                "Notification routing requires valid identifiers and event data.");
        }

        var preference = await db.UserNotificationPreferences
            .AsNoTracking()
            .Where(p =>
                p.OrganizationId == organizationId &&
                p.UserId == recipientUserId)
            .Select(p => new
            {
                p.EmailEnabled,
                p.InAppEnabled
            })
            .SingleOrDefaultAsync(ct);

        // No saved preference means both channels are enabled.
        var emailEnabled = preference?.EmailEnabled ?? true;
        var inAppEnabled = preference?.InAppEnabled ?? true;

        var now = DateTime.UtcNow;

        if (emailEnabled)
        {
            db.NotificationOutboxMessages.Add(
                new NotificationOutboxMessage
                {
                    OrganizationId = organizationId,
                    ComplaintId = complaintId,
                    RecipientUserId = recipientUserId,
                    EventType = eventType,
                    DeduplicationKey = deduplicationKey,
                    CreatedAt = now,
                    NextAttemptAt = now,
                    AttemptCount = 0
                });
        }

        if (!inAppEnabled)
            return;

        // Prevent creation of new inbox entries for users who
        // cannot currently access this organization.
        var eligible = await db.OrganizationMemberships
            .AsNoTracking()
            .AnyAsync(m =>
                m.OrganizationId == organizationId &&
                m.UserId == recipientUserId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed, ct);

        if (!eligible)
            return;

        db.InAppNotifications.Add(
            new InAppNotification
            {
                OrganizationId = organizationId,
                ComplaintId = complaintId,
                RecipientUserId = recipientUserId,
                EventType = eventType,
                DeduplicationKey = deduplicationKey,
                CreatedAt = now
            });
    }
}
