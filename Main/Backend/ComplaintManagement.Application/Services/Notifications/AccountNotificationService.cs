using System.Data;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Notifications;

/// <summary>
/// The signed-in account's own inbox, across organizations and for complaints in organizations the person
/// does not belong to. Every query is limited to the caller's rows, and access to each complaint is checked
/// again when it is shown or opened.
/// </summary>
public interface IAccountNotificationService
{
    Task<ServiceResult> ListAsync(RequestContext ctx, int? limit, long? beforeId, bool? unreadOnly, CancellationToken ct);
    Task<ServiceResult> GetUnreadCountAsync(RequestContext ctx, CancellationToken ct);
    Task<ServiceResult> OpenAsync(RequestContext ctx, long notificationId, CancellationToken ct);
    Task<ServiceResult> MarkReadAsync(RequestContext ctx, long notificationId, CancellationToken ct);
    Task<ServiceResult> MarkAllReadAsync(RequestContext ctx, CancellationToken ct);
    Task<ServiceResult> GetPreferencesAsync(RequestContext ctx, CancellationToken ct);
    Task<ServiceResult> UpdatePreferencesAsync(RequestContext ctx, UpdateNotificationPreferencesRequest request, CancellationToken ct);
}

public sealed class AccountNotificationService(IApplicationDbContext db, ILiveSignals signals)
    : IAccountNotificationService
{
    public async Task<ServiceResult> ListAsync(
        RequestContext ctx, int? limit, long? beforeId, bool? unreadOnly, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        if (limit is < 1 or > 100) return ServiceResults.BadRequest(new { message = "Limit must be between 1 and 100." });
        if (beforeId is <= 0) return ServiceResults.BadRequest(new { message = "beforeId must be positive." });

        var take = limit ?? 20;
        var query = db.InAppNotifications.AsNoTracking().Where(n => n.RecipientUserId == userId);
        if (beforeId is long cursor) query = query.Where(n => n.Id < cursor);
        if (unreadOnly == true) query = query.Where(n => n.ReadAt == null);

        var rows = await query.OrderByDescending(n => n.Id).Take(take + 1).ToListAsync(ct);
        var page = rows.Take(take).ToList();

        var complaintIds = page.Select(n => n.ComplaintId).Distinct().ToArray();
        var audiences = await ComplaintVisibility.AudiencesAsync(db, userId, complaintIds, ct);
        var visibleIds = audiences.Where(a => a.Value.Audience != ComplaintAudience.None).Select(a => a.Key).ToArray();
        var complaints = await db.Complaints.AsNoTracking()
            .Where(c => visibleIds.Contains(c.Id))
            .Select(c => new { c.Id, c.OrganizationId, c.Subject, c.PublicReference, OrganizationName = c.Organization.Name })
            .ToDictionaryAsync(c => c.Id, ct);

        var items = page.Select(n =>
            complaints.TryGetValue(n.ComplaintId, out var complaint) && complaint.OrganizationId == n.OrganizationId
                ? new AccountNotificationItem(n.Id,
                    NotificationEvents.Name(n.EventType, audiences[n.ComplaintId].Audience), true,
                    complaint.Subject, complaint.PublicReference, complaint.OrganizationName, n.CreatedAt, n.ReadAt)
                : new AccountNotificationItem(n.Id,
                    NotificationEvents.Name(string.Empty, ComplaintAudience.None), false,
                    null, null, null, n.CreatedAt, n.ReadAt))
            .ToList();

        ctx.NoStore();
        var hasMore = rows.Count > take;
        return ServiceResults.Ok(new AccountNotificationPage(items, hasMore, hasMore ? page[^1].Id : null));
    }

    public async Task<ServiceResult> GetUnreadCountAsync(RequestContext ctx, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var count = await db.InAppNotifications.AsNoTracking()
            .CountAsync(n => n.RecipientUserId == userId && n.ReadAt == null, ct);
        return ServiceResults.Ok(new AccountUnreadCountResponse(count));
    }

    public async Task<ServiceResult> OpenAsync(RequestContext ctx, long notificationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var notification = await ReadOwnAsync(notificationId, userId, ct);
        if (notification is null) return ServiceResults.NotFound();

        var readAt = await SetReadAsync(notification, userId, ct);
        var audience = await ComplaintVisibility.AudienceAsync(
            db, notification.OrganizationId, notification.ComplaintId, userId, ct);
        var reference = audience == ComplaintAudience.None ? null : await db.Complaints.AsNoTracking()
            .Where(c => c.Id == notification.ComplaintId)
            .Select(c => c.PublicReference)
            .SingleOrDefaultAsync(ct);

        ctx.NoStore();
        return ServiceResults.Ok(audience switch
        {
            ComplaintAudience.Staff => new OpenedNotificationResponse(notificationId, readAt, "complaint",
                notification.OrganizationId, notification.ComplaintId, reference),
            ComplaintAudience.Complainant when reference is not null => new OpenedNotificationResponse(
                notificationId, readAt, "tracking", null, null, reference),
            _ => new OpenedNotificationResponse(notificationId, readAt, "unavailable", null, null, null)
        });
    }

    public async Task<ServiceResult> MarkReadAsync(RequestContext ctx, long notificationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var notification = await ReadOwnAsync(notificationId, userId, ct);
        if (notification is null) return ServiceResults.NotFound();
        return ServiceResults.Ok(new NotificationReadResponse(notificationId, await SetReadAsync(notification, userId, ct)));
    }

    public async Task<ServiceResult> MarkAllReadAsync(RequestContext ctx, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var now = DateTime.UtcNow;
        var updated = await db.InAppNotifications
            .Where(n => n.RecipientUserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, (DateTime?)now), ct);
        if (updated > 0) signals.Publish(LiveSignalBatch.Inbox(userId));
        return ServiceResults.Ok(new MarkAllReadResponse(updated));
    }

    public async Task<ServiceResult> GetPreferencesAsync(RequestContext ctx, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var saved = await db.UserNotificationPreferences.AsNoTracking()
            .SingleOrDefaultAsync(p => p.OrganizationId == null && p.UserId == userId, ct);
        return ServiceResults.Ok(new AccountNotificationPreferencesResponse(
            saved?.EmailEnabled ?? true, saved?.InAppEnabled ?? true, saved?.UpdatedAt));
    }

    public async Task<ServiceResult> UpdatePreferencesAsync(
        RequestContext ctx, UpdateNotificationPreferencesRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var preference = await db.UserNotificationPreferences
            .FromSql($"SELECT * FROM [UserNotificationPreferences] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] IS NULL AND [UserId] = {userId}")
            .SingleOrDefaultAsync(ct);
        if (preference is null)
        {
            preference = new UserNotificationPreference { UserId = userId };
            db.UserNotificationPreferences.Add(preference);
        }

        preference.EmailEnabled = request.EmailEnabled;
        preference.InAppEnabled = request.InAppEnabled;
        preference.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ServiceResults.Ok(new AccountNotificationPreferencesResponse(
            preference.EmailEnabled, preference.InAppEnabled, preference.UpdatedAt));
    }

    // Someone else's notification and one that does not exist answer the same way.
    private Task<InAppNotification?> ReadOwnAsync(long id, int userId, CancellationToken ct) =>
        db.InAppNotifications.AsNoTracking().SingleOrDefaultAsync(n => n.Id == id && n.RecipientUserId == userId, ct);

    // A repeat keeps the first read time.
    private async Task<DateTime> SetReadAsync(InAppNotification notification, int userId, CancellationToken ct)
    {
        if (notification.ReadAt is DateTime already) return already;
        var now = DateTime.UtcNow;
        var updated = await db.InAppNotifications
            .Where(n => n.Id == notification.Id && n.RecipientUserId == userId && n.ReadAt == null)
            .ExecuteUpdateAsync(set => set.SetProperty(n => n.ReadAt, (DateTime?)now), ct);
        if (updated > 0) signals.Publish(LiveSignalBatch.Inbox(userId));
        return await db.InAppNotifications.AsNoTracking()
            .Where(n => n.Id == notification.Id)
            .Select(n => n.ReadAt!.Value)
            .SingleAsync(ct);
    }
}
