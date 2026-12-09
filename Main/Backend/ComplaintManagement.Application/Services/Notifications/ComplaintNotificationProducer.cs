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

        var recipients = (await AdministratorIdsAsync(db, complaint.OrganizationId, ct))
            .Where(id => id != complaint.SubmittedByUserId);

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

    /// <summary>Tells owners and administrators that a complaint lost its handler and needs another.</summary>
    public static async Task QueueUnassignedAsync(
        IApplicationDbContext db,
        Complaint complaint,
        IEnumerable<int> administratorIds,
        long assignmentHistoryId,
        CancellationToken ct)
    {
        foreach (var recipientId in administratorIds.Where(id => id != complaint.SubmittedByUserId))
        {
            await NotificationChannelRouter.QueueAsync(
                db,
                complaint.OrganizationId,
                complaint.Id,
                recipientId,
                NotificationEvents.Unassigned,
                $"unassigned:{assignmentHistoryId}:user:{recipientId}",
                ct);
        }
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

    /// <summary>Tells the registered complainant that staff replied publicly. Anonymous and guest
    /// complainants have no account, so nothing is queued or sent for them.</summary>
    public static Task QueuePublicReplyAsync(
        IApplicationDbContext db,
        Complaint complaint,
        long messageId,
        int authorUserId,
        CancellationToken ct)
    {
        if (complaint.IsAnonymous ||
            complaint.SubmittedByUserId is not int complainantId ||
            complainantId == authorUserId)
            return Task.CompletedTask;

        return NotificationChannelRouter.QueueAsync(
            db,
            complaint.OrganizationId,
            complaint.Id,
            complainantId,
            NotificationEvents.PublicReply,
            $"message:{messageId}:user:{complainantId}",
            ct);
    }

    /// <summary>
    /// Tells the assigned handler about a complainant's reply. If nobody who can still see the complaint
    /// is assigned, tells the organization's owners and administrators instead.
    /// </summary>
    public static async Task QueueComplainantReplyAsync(
        IApplicationDbContext db,
        Complaint complaint,
        long messageId,
        int? authorUserId,
        CancellationToken ct)
    {
        int[] recipients;

        if (complaint.AssignedToUserId is int assigneeId &&
            await ComplaintVisibility.AudienceAsync(
                db, complaint.OrganizationId, complaint.Id, assigneeId, ct) == ComplaintAudience.Staff)
            recipients = [assigneeId];
        else
            recipients = await AdministratorIdsAsync(db, complaint.OrganizationId, ct);

        foreach (var recipientId in recipients.Where(id =>
            id != authorUserId && id != complaint.SubmittedByUserId))
        {
            await NotificationChannelRouter.QueueAsync(
                db,
                complaint.OrganizationId,
                complaint.Id,
                recipientId,
                NotificationEvents.ComplainantReplied,
                $"message:{messageId}:user:{recipientId}",
                ct);
        }
    }

    /// <summary>Active, e-mail-confirmed owners and administrators of the organization.</summary>
    public static async Task<int[]> AdministratorIdsAsync(
        IApplicationDbContext db, int organizationId, CancellationToken ct)
    {
        var memberships = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == organizationId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => new { m.UserId, m.Role })
            .ToListAsync(ct);

        return memberships
            .Where(m =>
                OrganizationRole.TryNormalize(m.Role, out var role) &&
                role is OrganizationRole.Owner or OrganizationRole.Administrator)
            .Select(m => m.UserId)
            .Distinct()
            .ToArray();
    }
}
