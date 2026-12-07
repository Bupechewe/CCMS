using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationSetupController : ControllerBase
{


    [HttpPost("organizations/{organizationId:int}/setup/complete")]
    public async Task<IResult> CompleteAsync(int organizationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId))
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
