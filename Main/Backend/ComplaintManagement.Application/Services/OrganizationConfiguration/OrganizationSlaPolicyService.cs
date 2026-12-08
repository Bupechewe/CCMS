using ComplaintManagement.Application.Mappings;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.OrganizationConfiguration;

public sealed record UpdateSlaPolicyRequest(
        int ResponseTargetMinutes,
        int ResolutionTargetMinutes,
        bool IsActive = true);

public interface IOrganizationSlaPolicyService
{
    Task<ServiceResult> GetAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> UpsertAsync(RequestContext ctx, int organizationId, UpdateSlaPolicyRequest request, CancellationToken ct);
}

public sealed class OrganizationSlaPolicyService(IApplicationDbContext db) : IOrganizationSlaPolicyService
{
    public async Task<ServiceResult> GetAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!await CanManageAsync(
                organizationId, ctx.User, db, ct))
            return ServiceResults.Forbid();

        var policy = await db.OrganizationSlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.OrganizationId == organizationId, ct);

        return policy is null
            ? ServiceResults.NotFound(new
            {
                message = "No SLA policy configured."
            })
            : ServiceResults.Ok(policy.ToResponse());
    }

    public async Task<ServiceResult> UpsertAsync(RequestContext ctx, int organizationId, UpdateSlaPolicyRequest request, CancellationToken ct)
    {
        if (!await CanManageAsync(
                organizationId, ctx.User, db, ct))
            return ServiceResults.Forbid();

        var errors = UpdateSlaPolicyRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
        {
            return ServiceResults.BadRequest(new
            {
                message =
                    "Response target must be 1–525600 minutes; " +
                    "resolution target must be at least the response " +
                    "target and no more than 525600 minutes.",
                errors
            });
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        var policy = await db.OrganizationSlaPolicies
            .SingleOrDefaultAsync(
                p => p.OrganizationId == organizationId, ct);

        var now = DateTime.UtcNow;
        var changed = policy is null || policy.IsActive != request.IsActive ||
            policy.ResponseTargetMinutes != request.ResponseTargetMinutes ||
            policy.ResolutionTargetMinutes != request.ResolutionTargetMinutes;
        var eventType = policy is null ? "SlaPolicyCreated" : "SlaPolicyUpdated";

        if (policy is null)
        {
            policy = new OrganizationSlaPolicy
            {
                OrganizationId = organizationId,
                CreatedAt = now
            };

            db.OrganizationSlaPolicies.Add(policy);
        }

        policy.IsActive = request.IsActive;
        policy.ResponseTargetMinutes =
            request.ResponseTargetMinutes;
        policy.ResolutionTargetMinutes =
            request.ResolutionTargetMinutes;
        policy.UpdatedAt = now;

        // Saving the same values again is not a change, so it leaves no audit entry.
        if (changed && TryGetUserId(ctx.User, out var actorUserId))
        {
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId, ActorUserId = actorUserId,
                EventType = eventType, OccurredAt = now
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return ServiceResults.Ok(policy.ToResponse());
    }

    private static async Task<bool> CanManageAsync(
        int organizationId,
        ClaimsPrincipal principal,
        IApplicationDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue("sub"),
                out var userId))
            return false;

        var role = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);

        return OrganizationRolePermissions.HasPermission(
            role, OrganizationPermission.ManageSlaPolicies);
    }
}
