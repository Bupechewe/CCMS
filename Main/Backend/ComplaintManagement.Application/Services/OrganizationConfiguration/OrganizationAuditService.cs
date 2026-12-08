using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public interface IOrganizationAuditService
{
    Task<ServiceResult> GetAuditEventsAsync(RequestContext ctx, int organizationId, int? page, int? pageSize, string? eventType, bool? membershipOnly, CancellationToken ct);
}

public sealed class OrganizationAuditService(IApplicationDbContext db) : IOrganizationAuditService
{
    public async Task<ServiceResult> GetAuditEventsAsync(RequestContext ctx, int organizationId, int? page, int? pageSize, string? eventType, bool? membershipOnly, CancellationToken ct)
    {
        if (!int.TryParse(
                ctx.User.FindFirstValue("sub"),
                out var userId))
        {
            return ServiceResults.Unauthorized();
        }

        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 25;

        if (requestedPage < 1 || requestedPage > 1_000_000 ||
            requestedPageSize < 1 || requestedPageSize > 100)
        {
            return ServiceResults.BadRequest(new
            {
                message = "Page must be between 1 and 1000000, and pageSize between 1 and 100."
            });
        }

        if (eventType is { Length: > 100 })
        {
            return ServiceResults.BadRequest(new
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
            return ServiceResults.Forbid();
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
                e.OccurredAt,
                e.Details
            })
            .ToListAsync(ct);

        return ServiceResults.Ok(new
        {
            page = requestedPage,
            pageSize = requestedPageSize,
            totalCount,
            items
        });
    }
}
