using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public interface IOrganizationSetupService
{
    Task<ServiceResult> CompleteAsync(RequestContext ctx, int organizationId, CancellationToken ct);
}

public sealed class OrganizationSetupService(IApplicationDbContext db) : IOrganizationSetupService
{
    public async Task<ServiceResult> CompleteAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!int.TryParse(ctx.User.FindFirstValue("sub"), out var userId))
            return ServiceResults.Unauthorized();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true } || !await db.OrganizationMemberships.AnyAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Role == OrganizationRole.Owner && m.User.IsActive && m.User.EmailConfirmed, ct))
            return ServiceResults.Forbid();

        if (organization.SetupCompletedAt is null)
        {
            var now = DateTime.UtcNow;
            organization.SetupCompletedAt = now;
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId, ActorUserId = userId, OccurredAt = now,
                EventType = "OrganizationSetupCompleted"
            });
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new { organization.SetupCompletedAt });
    }
}
