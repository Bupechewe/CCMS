using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Notifications;

public static class ComplaintNotificationProducer
{
    public static async Task QueueSubmittedAsync(
        IApplicationDbContext db,
        Complaint complaint,
        CancellationToken ct)
    {
        if (complaint.Id <= 0)
            throw new InvalidOperationException(
                "The complaint must be saved before notifications are queued.");

        var memberships = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == complaint.OrganizationId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => new
            {
                m.UserId,
                m.Role
            })
            .ToListAsync(ct);

        var recipients = memberships
            .Where(m =>
                OrganizationRole.TryNormalize(m.Role, out var role) &&
                role is OrganizationRole.Owner or OrganizationRole.Administrator)
            .Where(m => m.UserId != complaint.SubmittedByUserId)
            .Select(m => m.UserId)
            .Distinct();

        foreach (var recipientId in recipients)
        {
            await NotificationChannelRouter.QueueAsync(
                db,
                complaint.OrganizationId,
                complaint.Id,
                recipientId,
                "ComplaintSubmitted",
                $"complaint:{complaint.Id}:submitted:user:{recipientId}",
                ct);
        }
    }

    public static Task QueueAssignedAsync(
        IApplicationDbContext db,
        Complaint complaint,
        int recipientUserId,
        long assignmentHistoryId,
        CancellationToken ct)
    {
        if (recipientUserId <= 0 || assignmentHistoryId <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(assignmentHistoryId));

        return NotificationChannelRouter.QueueAsync(
            db,
            complaint.OrganizationId,
            complaint.Id,
            recipientUserId,
            "ComplaintAssigned",
            $"assignment:{assignmentHistoryId}:user:{recipientUserId}",
            ct);
    }

    public static Task QueueStatusChangedAsync(
        IApplicationDbContext db,
        Complaint complaint,
        int recipientUserId,
        long lifecycleHistoryId,
        CancellationToken ct)
    {
        if (recipientUserId <= 0 || lifecycleHistoryId <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(lifecycleHistoryId));

        return NotificationChannelRouter.QueueAsync(
            db,
            complaint.OrganizationId,
            complaint.Id,
            recipientUserId,
            "ComplaintStatusChanged",
            $"lifecycle:{lifecycleHistoryId}:user:{recipientUserId}",
            ct);
    }

}
