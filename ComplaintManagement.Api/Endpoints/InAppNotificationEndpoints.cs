using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class InAppNotificationEndpoints
{
    public static void MapInAppNotificationEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(
            "/api/organizations/{organizationId:int}/notifications")
            .RequireAuthorization()
            .WithTags("In-App Notifications");

        group.MapGet("", ListAsync);
        group.MapGet("/unread-count", GetUnreadCountAsync);
        group.MapPatch("/{notificationId:long}/read", MarkReadAsync);
    }

    private static async Task<int?> GetEligibleUserIdAsync(
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        int organizationId,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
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

    private static async Task<IResult> ListAsync(
        int organizationId,
        int? limit,
        long? beforeId,
        bool? unreadOnly,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (limit is < 1 or > 100)
            return Results.BadRequest(new
            {
                message = "Limit must be between 1 and 100."
            });

        if (beforeId is <= 0)
            return Results.BadRequest(new
            {
                message = "beforeId must be positive."
            });

        var userId = await GetEligibleUserIdAsync(
            principal, db, organizationId, ct);

        if (userId is null)
            return Results.Forbid();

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

        return Results.Ok(new
        {
            Items = items,
            HasMore = hasMore,
            NextBeforeId = hasMore
                ? items[^1].Id
                : (long?)null
        });
    }

    private static async Task<IResult> GetUnreadCountAsync(
        int organizationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        var userId = await GetEligibleUserIdAsync(
            principal, db, organizationId, ct);

        if (userId is null)
            return Results.Forbid();

        var count = await db.InAppNotifications
            .AsNoTracking()
            .CountAsync(n =>
                n.OrganizationId == organizationId &&
                n.RecipientUserId == userId.Value &&
                n.ReadAt == null, ct);

        return Results.Ok(new
        {
            OrganizationId = organizationId,
            UnreadCount = count
        });
    }

    private static async Task<IResult> MarkReadAsync(
        int organizationId,
        long notificationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        var userId = await GetEligibleUserIdAsync(
            principal, db, organizationId, ct);

        if (userId is null)
            return Results.Forbid();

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
                return Results.NotFound();
        }

        var readAt = await db.InAppNotifications
            .AsNoTracking()
            .Where(n =>
                n.Id == notificationId &&
                n.OrganizationId == organizationId &&
                n.RecipientUserId == userId.Value)
            .Select(n => n.ReadAt)
            .SingleAsync(ct);

        return Results.Ok(new
        {
            Id = notificationId,
            ReadAt = readAt
        });
    }
}
