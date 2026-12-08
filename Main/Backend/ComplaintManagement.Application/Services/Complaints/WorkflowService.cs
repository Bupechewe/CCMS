using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Complaints;

public interface IWorkflowService
{
    Task<ServiceResult> GetOrganizationsWorkflows(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> PatchOrganizationsWorkflowsStatesLifecycleStage(RequestContext ctx, int organizationId, int stateId, UpdateWorkflowStateLifecycleStageRequest request, CancellationToken ct);
}

public sealed class WorkflowService(IApplicationDbContext db) : IWorkflowService
{
    public async Task<ServiceResult> GetOrganizationsWorkflows(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();

        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);

        if (membership is null)
            return ServiceResults.Forbid();

        if (!OrganizationRolePermissions.HasPermission(
            membership.Role, OrganizationPermission.ConfigureWorkflows))
            return ServiceResults.Forbid();

        var intakeWorkflowId = await ComplaintWorkflowService.InitialStates(db, organizationId)
            .Select(s => (int?)s.WorkflowDefinitionId).FirstOrDefaultAsync(ct);
        var definitions = await db.WorkflowDefinitions.AsNoTracking()
            .Where(w => w.OrganizationId == organizationId)
            .OrderBy(w => w.Name)
            .Select(w => new
            {
                w.Id,
                w.Name,
                w.IsActive,
                w.IsPublished,
                IsCurrentIntake = w.Id == intakeWorkflowId,
                w.CreatedAt,
                States = db.WorkflowStates.AsNoTracking()
                    .Where(s => s.WorkflowDefinitionId == w.Id)
                    .OrderBy(s => s.DisplayOrder)
                    .ThenBy(s => s.Id)
                    .Select(s => new
                    {
                        s.Id,
                        s.Name,
                        s.Code,
                        s.IsInitial,
                        s.IsFinal,
                        s.LifecycleStage,
                        s.DisplayOrder
                    }).ToList(),
                Transitions = db.WorkflowTransitions.AsNoTracking()
                    .Where(t => t.WorkflowDefinitionId == w.Id)
                    .OrderBy(t => t.Name)
                    .Select(t => new
                    {
                        t.Id,
                        t.Name,
                        t.FromStateId,
                        FromState = t.FromState.Name,
                        t.ToStateId,
                        ToState = t.ToState.Name
                    }).ToList()
            })
            .ToListAsync(ct);

        return ServiceResults.Ok(definitions);
    }

    public async Task<ServiceResult> PatchOrganizationsWorkflowsStatesLifecycleStage(RequestContext ctx, int organizationId, int stateId, UpdateWorkflowStateLifecycleStageRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ConfigureWorkflows)) return ServiceResults.Forbid();
        var stageErrors = UpdateWorkflowStateLifecycleStageRequestValidator.Instance.Check(request);
        if (stageErrors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Lifecycle stage must be Active, Resolved, or Closed.", errors = stageErrors });
        var stage = request.LifecycleStage.Trim().ToLowerInvariant();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        if (await db.LockOrganizationAsync(organizationId, ct) is not { IsActive: true }) return ServiceResults.Forbid();
        // Lock complaints before workflow states, matching the complaint-transition endpoint's lock order.
        // This prevents a concurrent transition from entering the state while its meaning changes.
        var complaintsInState = await db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [OrganizationId] = {organizationId} AND [WorkflowStateId] = {stateId}")
            .ToListAsync(ct);
        var state = await db.WorkflowStates.FromSql(
            $"SELECT s.* FROM [WorkflowStates] AS s WITH (UPDLOCK, HOLDLOCK) INNER JOIN [WorkflowDefinitions] AS w ON w.[Id] = s.[WorkflowDefinitionId] WHERE s.[Id] = {stateId} AND w.[OrganizationId] = {organizationId}")
            .SingleOrDefaultAsync(ct);
        if (state is null) return ServiceResults.NotFound();
        if (await db.WorkflowDefinitions.AnyAsync(w => w.Id == state.WorkflowDefinitionId && w.IsPublished, ct))
            return ServiceResults.Conflict(new { message = "Published workflow states are immutable. Publish a revision to make changes." });
        if (complaintsInState.Count > 0 || await db.ComplaintLifecycleHistory.AnyAsync(h =>
            h.OrganizationId == organizationId && (h.FromWorkflowStateId == stateId || h.ToWorkflowStateId == stateId), ct))
            return ServiceResults.Conflict(new { message = "A workflow state's lifecycle stage cannot be changed after complaints have entered that state." });
        var previousStage = state.LifecycleStage;
        state.LifecycleStage = char.ToUpperInvariant(stage[0]) + stage[1..];
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = userId,
            EventType = "WorkflowStateLifecycleStageUpdated", OccurredAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new { state.Id, state.Name, state.Code, PreviousLifecycleStage = previousStage, state.LifecycleStage });
    }
}
