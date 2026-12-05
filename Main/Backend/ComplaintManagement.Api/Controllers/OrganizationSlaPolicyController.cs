using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Data;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationSlaPolicyController : ControllerBase
{
    private const int MaximumTargetMinutes = 525600;

    public sealed record UpdateSlaPolicyRequest(
        int ResponseTargetMinutes,
        int ResolutionTargetMinutes,
        bool IsActive = true);



    private static async Task<bool> CanManageAsync(
        int organizationId,
        ClaimsPrincipal principal,
        IApplicationDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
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

    private static object ToResponse(OrganizationSlaPolicy policy) =>
        new
        {
            policy.Id,
            policy.OrganizationId,
            policy.IsActive,
            policy.ResponseTargetMinutes,
            policy.ResolutionTargetMinutes,
            TimeBasis = "UTC calendar minutes",
            policy.CreatedAt,
            policy.UpdatedAt
        };

    [HttpGet("organizations/{organizationId:int}/sla-policy")]
    public async Task<IResult> GetAsync(int organizationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!await CanManageAsync(
                organizationId, User, db, ct))
            return Results.Forbid();

        var policy = await db.OrganizationSlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.OrganizationId == organizationId, ct);

        return policy is null
            ? Results.NotFound(new
            {
                message = "No SLA policy configured."
            })
            : Results.Ok(ToResponse(policy));
    }

    [HttpPut("organizations/{organizationId:int}/sla-policy")]
    public async Task<IResult> UpsertAsync(int organizationId, [FromBody] UpdateSlaPolicyRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!await CanManageAsync(
                organizationId, User, db, ct))
            return Results.Forbid();

        if (request.ResponseTargetMinutes < 1 ||
            request.ResponseTargetMinutes > MaximumTargetMinutes ||
            request.ResolutionTargetMinutes <
                request.ResponseTargetMinutes ||
            request.ResolutionTargetMinutes > MaximumTargetMinutes)
        {
            return Results.BadRequest(new
            {
                message =
                    "Response target must be 1–525600 minutes; " +
                    "resolution target must be at least the response " +
                    "target and no more than 525600 minutes."
            });
        }

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.Serializable, ct);

        var policy = await db.OrganizationSlaPolicies
            .SingleOrDefaultAsync(
                p => p.OrganizationId == organizationId, ct);

        var now = DateTime.UtcNow;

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

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Results.Ok(ToResponse(policy));
    }
}
