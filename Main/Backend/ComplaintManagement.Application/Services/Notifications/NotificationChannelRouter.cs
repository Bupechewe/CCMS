using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;

namespace ComplaintManagement.Application.Services.Notifications;

public static class NotificationChannelRouter
{
    /// <summary>
    /// Queues enabled notification channels in the caller's
    /// existing database transaction.
    /// Does not save changes or commit.
    /// Nothing is queued for someone who cannot see the complaint.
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

        var audience = await ComplaintVisibility.AudienceAsync(
            db, organizationId, complaintId, recipientUserId, ct);

        if (audience == ComplaintAudience.None ||
            (audience == ComplaintAudience.Complainant && !NotificationEvents.MayReachComplainant(eventType)))
            return;

        var (emailEnabled, inAppEnabled) = await NotificationPreferences.ReadAsync(
            db, organizationId, recipientUserId, ct);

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

        if (inAppEnabled)
        {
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
}
