using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services;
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
public sealed class WorkflowPublicationController : ControllerBase
{


    [HttpPost("organizations/{organizationId:int}/workflows/publish")]
    public async Task<IResult> PublishAsync(int organizationId, [FromBody] PublishWorkflowRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(JwtRegisteredClaimNames.Sub), out var userId))
            return Results.Unauthorized();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true }) return Results.Forbid();

        var role = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
                m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);
        if (!OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ConfigureWorkflows))
            return Results.Forbid();

        var (draft, error) = ComplaintWorkflowService.Validate(request);
        if (draft is null) return Results.BadRequest(new { message = error });

        var currentId = await ComplaintWorkflowService.InitialStates(db, organizationId)
            .Select(s => (int?)s.WorkflowDefinitionId).FirstOrDefaultAsync(ct);
        if (currentId != request.ExpectedIntakeWorkflowId)
            return Results.Conflict(new { message = "The intake workflow changed. Reload it before publishing your revision." });

        var (workflow, initial) = await ComplaintWorkflowService.AddPublishedWorkflowAsync(db, organizationId, draft, ct);
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = userId, EventType = "ComplaintWorkflowPublished",
            OccurredAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Created($"/api/organizations/{organizationId}/workflows",
            new { workflow.Id, workflow.Name, InitialState = initial.Name });
    }
}
