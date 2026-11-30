using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

internal static class OrganizationSetupEndpoints
{
    internal static void MapOrganizationSetupEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/organizations/{organizationId:int}/setup/complete", CompleteAsync)
            .RequireAuthorization().WithTags("Organization Administration");
    }

    private static async Task<IResult> CompleteAsync(
        int organizationId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct)
    {
        if (!int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId))
            return Results.Unauthorized();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true } || !await db.OrganizationMemberships.AnyAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Role == OrganizationRole.Owner && m.User.IsActive && m.User.EmailConfirmed, ct))
            return Results.Forbid();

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
        return Results.Ok(new { organization.SetupCompletedAt });
    }
}
