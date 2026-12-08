using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public interface IInAppNotificationService
{
    Task<ServiceResult> ListAsync(RequestContext ctx, int organizationId, int? limit, long? beforeId, bool? unreadOnly, CancellationToken ct);
    Task<ServiceResult> GetUnreadCountAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> MarkReadAsync(RequestContext ctx, int organizationId, long notificationId, CancellationToken ct);
}

public sealed class InAppNotificationService(IApplicationDbContext db, ILiveSignals signals) : IInAppNotificationService
{
    public async Task<ServiceResult> ListAsync(RequestContext ctx, int organizationId, int? limit, long? beforeId, bool? unreadOnly, CancellationToken ct)
    {
        if (limit is < 1 or > 100)
            return ServiceResults.BadRequest(new
            {
                message = "Limit must be between 1 and 100."
            });

        if (beforeId is <= 0)
            return ServiceResults.BadRequest(new
            {
                message = "beforeId must be positive."
            });

        var userId = await GetEligibleUserIdAsync(
            ctx.User, db, organizationId, ct);

        if (userId is null)
            return ServiceResults.Forbid();

        var requestedLimit = limit ?? 20;

        var query = db.InAppNotifications
            .AsNoTracking()
            .Where(n =>
                n.OrganizationId == organizationId &&
                n.RecipientUserId == userId.Value);

        if (beforeId is long cursor)
            query = query.Where(n => n.Id < cursor);

        if (unreadOnly == true)
            query = query.Where(n => n.ReadAt == null);

        var rows = await query
            .OrderByDescending(n => n.Id)
            .Select(n => new
            {
                n.Id,
                n.OrganizationId,
                n.ComplaintId,
                n.EventType,
                n.CreatedAt,
                n.ReadAt
            })
            .Take(requestedLimit + 1)
            .ToListAsync(ct);

        var hasMore = rows.Count > requestedLimit;

        var items = rows.Take(requestedLimit).ToArray();

        return ServiceResults.Ok(new
        {
            Items = items,
            HasMore = hasMore,
            NextBeforeId = hasMore
                ? items[^1].Id
                : (long?)null
        });
    }

    public async Task<ServiceResult> GetUnreadCountAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        var userId = await GetEligibleUserIdAsync(
            ctx.User, db, organizationId, ct);

        if (userId is null)
            return ServiceResults.Forbid();

        var count = await db.InAppNotifications
            .AsNoTracking()
            .CountAsync(n =>
                n.OrganizationId == organizationId &&
                n.RecipientUserId == userId.Value &&
                n.ReadAt == null, ct);

        return ServiceResults.Ok(new
        {
            OrganizationId = organizationId,
            UnreadCount = count
        });
    }

    public async Task<ServiceResult> MarkReadAsync(RequestContext ctx, int organizationId, long notificationId, CancellationToken ct)
    {
        var userId = await GetEligibleUserIdAsync(
            ctx.User, db, organizationId, ct);

        if (userId is null)
            return ServiceResults.Forbid();

        var now = DateTime.UtcNow;

        // Atomic update ensures repeated calls cannot overwrite
        // the original read timestamp.
        var updated = await db.InAppNotifications
            .Where(n =>
                n.Id == notificationId &&
                n.OrganizationId == organizationId &&
                n.RecipientUserId == userId.Value &&
                n.ReadAt == null)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(
                    n => n.ReadAt, (DateTime?)now),
                ct);

        // A set-based update, so the person's other open tabs are told here.
        if (updated > 0) signals.Publish(LiveSignalBatch.Inbox(userId.Value));

        if (updated == 0)
        {
            // An already-read notification remains readable.
            // Foreign or nonexistent IDs are indistinguishable.
            var exists = await db.InAppNotifications
                .AsNoTracking()
                .AnyAsync(n =>
                    n.Id == notificationId &&
                    n.OrganizationId == organizationId &&
                    n.RecipientUserId == userId.Value, ct);

            if (!exists)
                return ServiceResults.NotFound();
        }

        var readAt = await db.InAppNotifications
            .AsNoTracking()
            .Where(n =>
                n.Id == notificationId &&
                n.OrganizationId == organizationId &&
                n.RecipientUserId == userId.Value)
            .Select(n => n.ReadAt)
            .SingleAsync(ct);

        return ServiceResults.Ok(new
        {
            Id = notificationId,
            ReadAt = readAt
        });
    }

    private static async Task<int?> GetEligibleUserIdAsync(
        ClaimsPrincipal principal,
        IApplicationDbContext db,
        int organizationId,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue("sub"),
                out var userId))
            return null;

        var eligible = await db.OrganizationMemberships
            .AsNoTracking()
            .AnyAsync(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed, ct);

        return eligible ? userId : null;
    }
}
