using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Complaints;

public interface IWorkflowPublicationService
{
    Task<ServiceResult> PublishAsync(RequestContext ctx, int organizationId, PublishWorkflowRequest request, CancellationToken ct);
}

public sealed class WorkflowPublicationService(IApplicationDbContext db) : IWorkflowPublicationService
{
    public async Task<ServiceResult> PublishAsync(RequestContext ctx, int organizationId, PublishWorkflowRequest request, CancellationToken ct)
    {
        if (!int.TryParse(ctx.User.FindFirstValue("sub"), out var userId))
            return ServiceResults.Unauthorized();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true }) return ServiceResults.Forbid();

        var role = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
                m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);
        if (!OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ConfigureWorkflows))
            return ServiceResults.Forbid();

        var (draft, error) = ComplaintWorkflowService.Validate(request);
        if (draft is null) return ServiceResults.BadRequest(new { message = error });

        var currentId = await ComplaintWorkflowService.InitialStates(db, organizationId)
            .Select(s => (int?)s.WorkflowDefinitionId).FirstOrDefaultAsync(ct);
        if (currentId != request.ExpectedIntakeWorkflowId)
            return ServiceResults.Conflict(new { message = "The intake workflow changed. Reload it before publishing your revision." });

        var (workflow, initial) = await ComplaintWorkflowService.AddPublishedWorkflowAsync(db, organizationId, draft, ct);
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = userId, EventType = "ComplaintWorkflowPublished",
            OccurredAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Created($"/api/organizations/{organizationId}/workflows",
            new { workflow.Id, workflow.Name, InitialState = initial.Name });
    }
}
