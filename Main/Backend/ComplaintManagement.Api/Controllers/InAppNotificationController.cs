using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class InAppNotificationController : ControllerBase
{


    private static async Task<int?> GetEligibleUserIdAsync(
        ClaimsPrincipal principal,
        IApplicationDbContext db,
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

    [HttpGet("organizations/{organizationId:int}/notifications")]
    public async Task<IResult> ListAsync(int organizationId, int? limit, long? beforeId, bool? unreadOnly, [FromServices] IApplicationDbContext db, CancellationToken ct)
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
            User, db, organizationId, ct);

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

    [HttpGet("organizations/{organizationId:int}/notifications/unread-count")]
    public async Task<IResult> GetUnreadCountAsync(int organizationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var userId = await GetEligibleUserIdAsync(
            User, db, organizationId, ct);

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

    [HttpPatch("organizations/{organizationId:int}/notifications/{notificationId:long}/read")]
    public async Task<IResult> MarkReadAsync(int organizationId, long notificationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var userId = await GetEligibleUserIdAsync(
            User, db, organizationId, ct);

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
