using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class OrganizationAuditEndpoints
{
    public static void MapOrganizationAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/organizations/{organizationId:int}/audit-events",
            GetAuditEventsAsync)
            .RequireAuthorization()
            .WithTags("Organization Audit");
    }

    private static async Task<IResult> GetAuditEventsAsync(
        int organizationId,
        int? page,
        int? pageSize,
        string? eventType,
        bool? membershipOnly,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
                out var userId))
        {
            return Results.Unauthorized();
        }

        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 25;

        if (requestedPage < 1 || requestedPage > 1_000_000 ||
            requestedPageSize < 1 || requestedPageSize > 100)
        {
            return Results.BadRequest(new
            {
                message = "Page must be between 1 and 1000000, and pageSize between 1 and 100."
            });
        }

        if (eventType is { Length: > 100 })
        {
            return Results.BadRequest(new
            {
                message = "Event type must not exceed 100 characters."
            });
        }

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => new { m.Role })
            .SingleOrDefaultAsync(ct);

        if (membership is null ||
            !OrganizationRolePermissions.HasPermission(
                membership.Role,
                OrganizationPermission.ViewAuditLog))
        {
            return Results.Forbid();
        }

        var query = db.OrganizationAuditEvents
            .AsNoTracking()
            .Where(e => e.OrganizationId == organizationId);

        if (membershipOnly == true)
            query = query.Where(e => e.EventType.StartsWith("Membership") || e.EventType.StartsWith("OrganizationOwnership"));

        if (!string.IsNullOrWhiteSpace(eventType))
        {
            var filter = eventType.Trim();
            query = query.Where(e => e.EventType == filter);
        }

        var totalCount = await query.CountAsync(ct);
        var offset = (requestedPage - 1) * requestedPageSize;

        var items = await query
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Skip(offset)
            .Take(requestedPageSize)
            .Select(e => new
            {
                e.Id,
                e.EventType,
                e.ActorUserId,
                e.TargetUserId,
                e.TargetComplaintId,
                e.TargetEmail,
                e.OccurredAt
            })
            .ToListAsync(ct);

        return Results.Ok(new
        {
            page = requestedPage,
            pageSize = requestedPageSize,
            totalCount,
            items
        });
    }
}
