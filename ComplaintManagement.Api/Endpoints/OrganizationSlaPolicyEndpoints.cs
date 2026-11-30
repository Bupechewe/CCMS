using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Data;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class OrganizationSlaPolicyEndpoints
{
    private const int MaximumTargetMinutes = 525600;

    public sealed record UpdateSlaPolicyRequest(
        int ResponseTargetMinutes,
        int ResolutionTargetMinutes,
        bool IsActive = true);

    public static void MapOrganizationSlaPolicyEndpoints(
        this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(
            "/api/organizations/{organizationId:int}/sla-policy")
            .RequireAuthorization()
            .WithTags("SLA Policies");

        group.MapGet("", GetAsync);
        group.MapPut("", UpsertAsync);
    }

    private static async Task<bool> CanManageAsync(
        int organizationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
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

    private static async Task<IResult> GetAsync(
        int organizationId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!await CanManageAsync(
                organizationId, principal, db, ct))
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

    private static async Task<IResult> UpsertAsync(
        int organizationId,
        UpdateSlaPolicyRequest request,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!await CanManageAsync(
                organizationId, principal, db, ct))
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
