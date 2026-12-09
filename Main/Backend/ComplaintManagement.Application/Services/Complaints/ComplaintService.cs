using ComplaintManagement.Application.Services.Idempotency;
using ComplaintManagement.Application.Mappings;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Application.Services;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Complaints;

public interface IComplaintService
{
    Task<ServiceResult> PostOrganizationsComplaints(RequestContext ctx, int organizationId, CreateComplaintRequest request, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsComplaints(RequestContext ctx, int organizationId, int? page, int? pageSize, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsComplaintsByComplaintId(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
    Task<ServiceResult> PatchOrganizationsComplaintsAssignment(RequestContext ctx, int organizationId, int complaintId, UpdateComplaintAssignmentRequest request, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsComplaintsAssignmentHistory(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
    Task<ServiceResult> PatchOrganizationsComplaintsStatus(RequestContext ctx, int organizationId, int complaintId, UpdateComplaintStatusRequest request, CancellationToken ct);
    Task<ServiceResult> PatchOrganizationsComplaintsPriority(RequestContext ctx, int organizationId, int complaintId, UpdateComplaintPriorityRequest request, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsComplaintsLifecycleHistory(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsComplaintsPriorityHistory(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
}

public sealed class ComplaintService(IApplicationDbContext db, IIdempotencyService idempotency) : IComplaintService
{
    public async Task<ServiceResult> PostOrganizationsComplaints(RequestContext ctx, int organizationId, CreateComplaintRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        if (organizationId <= 0) return ServiceResults.BadRequest(new { message = "Invalid organization." });
        var textErrors = CreateComplaintRequestValidator.Instance.Check(request);
        if (textErrors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Subject (1–200 characters) and description (1–5000 characters) are required.", errors = textErrors });

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.OrganizationId == organizationId && m.UserId == userId &&
                                      m.IsActive && m.Organization.IsActive && m.Organization.AllowRegisteredSubmissions && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();

        return await idempotency.RunAsync(ctx, $"user:{userId}",
            new { operation = "complaint", organizationId, request }, async attempt =>
        {
            if (request.CategoryId is <= 0 || request.DepartmentId is <= 0)
                return ServiceResults.BadRequest(new
                {
                    message = "CategoryId and DepartmentId must be positive when supplied."
                });

            if (request.CategoryId is int categoryId &&
                !await db.ComplaintCategories.AsNoTracking().AnyAsync(
                    c => c.Id == categoryId &&
                         c.OrganizationId == organizationId &&
                         c.IsActive, ct))
                return ServiceResults.BadRequest(new
                {
                    message = "Selected category is invalid or inactive."
                });

            if (request.DepartmentId is int departmentId &&
                !await db.OrganizationDepartments.AsNoTracking().AnyAsync(
                    d => d.Id == departmentId &&
                         d.OrganizationId == organizationId &&
                         d.IsActive, ct))
                return ServiceResults.BadRequest(new
                {
                    message = "Selected department is invalid or inactive."
                });

            await using var notificationTransaction = await db.Database.BeginTransactionAsync(ct);
            var organization = await db.LockOrganizationAsync(organizationId, ct);
            if (organization is not { IsActive: true, AllowRegisteredSubmissions: true }) return ServiceResults.Forbid();
            var initialState = await ComplaintWorkflowService.GetInitialStateAsync(db, organizationId, ct);

            var complaint = new Complaint
            {
                OrganizationId = organizationId,
                PublicReference = GenerateComplaintReference(),
                CategoryId = request.CategoryId,
                DepartmentId = request.DepartmentId,
                SubmittedByUserId = userId,
                Subject = request.Subject.Trim(),
                Description = request.Description.Trim(),
                CurrentState = initialState,
                Status = initialState.Name,
                SubmittedAt = DateTime.UtcNow
            };

            db.Complaints.Add(complaint);
            await db.SaveChangesAsync(ct);

            await ComplaintNotificationProducer.QueueSubmittedAsync(
                db, complaint, ct);

            await ComplaintManagement.Application.Services.Sla.ComplaintSlaService
                .QueueInitialCycleAsync(db, complaint, ct);

            await db.SaveChangesAsync(ct);
            var location = $"/api/organizations/{organizationId}/complaints/{complaint.Id}";
            var created = complaint.ToCreatedResponse();
            await attempt.SaveAsync(201, location, created, ct);
            await notificationTransaction.CommitAsync(ct);

            return ServiceResults.Created(location, created);
        }, ct);
    }

    public async Task<ServiceResult> GetOrganizationsComplaints(RequestContext ctx, int organizationId, int? page, int? pageSize, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var requestedPage = page ?? 1;
        var requestedPageSize = pageSize ?? 25;
        if (requestedPage is < 1 or > 1_000_000 || requestedPageSize is < 1 or > 100)
            return ServiceResults.BadRequest(new { message = "Page must be between 1 and 1000000, and pageSize between 1 and 100." });
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();

        var query = db.Complaints.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.SubmittedByUserId != userId);
        if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints))
        {
            // Organization-wide complaint visibility.
        }
        else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
            query = query.Where(c => c.AssignedToUserId == userId);
        else return ServiceResults.Forbid();

        ctx.ResponseHeaders["X-Total-Count"] = (await query.CountAsync(ct)).ToString();
        var rows = await query.OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
            .Skip((requestedPage - 1) * requestedPageSize).Take(requestedPageSize)
            .Select(c => new { c.Id, c.Subject, c.Description, c.Status, c.SubmittedAt, c.UpdatedAt,
                c.PublicReference, c.CategoryId, c.DepartmentId,
                c.AssignedToUserId, AssignedTo = c.AssignedToUser == null ? null : c.AssignedToUser.FullName,
                c.Priority, c.ResolvedAt, c.ResolvedByUserId, c.ResolutionSummary, c.ClosedAt, c.ClosedByUserId,
                c.LastReopenedAt, c.LastReopenedByUserId, WorkflowState = c.CurrentState == null ? null : c.CurrentState.Name,
                LifecycleStage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage })
            .ToListAsync(ct);
        return ServiceResults.Ok(rows);
    }

    public async Task<ServiceResult> GetOrganizationsComplaintsByComplaintId(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();

        var query = db.Complaints.AsNoTracking().Where(c => c.Id == complaintId && c.OrganizationId == organizationId);
        if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints))
        {
            // Organization-wide complaint visibility.
        }
        else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
            query = query.Where(c => c.AssignedToUserId == userId);
        else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints))
            query = query.Where(c => c.SubmittedByUserId == userId);
        else return ServiceResults.Forbid();

        var canTransition = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TransitionComplaints);
        var canChangePriority = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageComplaintPriority);
        var canAssign = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageAssignments);
        var canWriteStaffMessages = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints);
        var canWriteOwnMessages = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnOwnComplaints);

        var complaint = await query.Select(c => new { c.Id, c.OrganizationId, c.Subject, c.Description, c.Status,
            c.SubmittedAt, c.UpdatedAt, c.SubmittedByUserId, c.IsAnonymous, c.AnonymousContentPurgedAt,
            c.PublicReference, c.CategoryId, c.DepartmentId,
            c.AssignedToUserId,
            AssignedTo = c.AssignedToUser == null ? null : c.AssignedToUser.FullName,
            c.Priority, c.ResolvedAt, c.ResolvedByUserId, c.ResolutionSummary, c.ClosedAt, c.ClosedByUserId,
            c.LastReopenedAt, c.LastReopenedByUserId, WorkflowState = c.CurrentState == null ? null : c.CurrentState.Name,
            LifecycleStage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
            CanTransition = canTransition && c.AnonymousContentPurgedAt == null,
            CanChangePriority = canChangePriority && c.AnonymousContentPurgedAt == null,
            CanAssign = canAssign && c.AnonymousContentPurgedAt == null,
            CanWriteStaffMessages = canWriteStaffMessages && c.AnonymousContentPurgedAt == null,
            CanWriteOwnMessages = canWriteOwnMessages && c.SubmittedByUserId == userId,
            AllowedTransitions = db.WorkflowTransitions
                .Where(t => canTransition && c.AnonymousContentPurgedAt == null && t.FromStateId == c.WorkflowStateId &&
                    t.ToStateId != t.FromStateId &&
                    t.WorkflowDefinition.OrganizationId == organizationId && t.WorkflowDefinition.IsActive &&
                    t.FromState.WorkflowDefinitionId == t.WorkflowDefinitionId &&
                    t.ToState.WorkflowDefinitionId == t.WorkflowDefinitionId &&
                    t.ToState.Name.Length <= 50 &&
                    (t.ToState.LifecycleStage != "Closed" || (t.FromState.LifecycleStage == "Resolved" && c.ResolvedAt != null)) &&
                    (t.ToState.LifecycleStage != "Resolved" || t.FromState.LifecycleStage != "Closed"))
                .OrderBy(t => t.ToState.DisplayOrder).ThenBy(t => t.ToStateId)
                .Select(t => new
                {
                    StateId = t.ToStateId,
                    t.ToState.Name,
                    t.ToState.LifecycleStage,
                    RequiresReason = t.ToState.LifecycleStage == "Active" &&
                        (t.FromState.LifecycleStage == "Resolved" || t.FromState.LifecycleStage == "Closed")
                }).ToList()
        }).FirstOrDefaultAsync(ct);
        return complaint is null ? ServiceResults.NotFound() : ServiceResults.Ok(complaint);
    }

    public async Task<ServiceResult> PatchOrganizationsComplaintsAssignment(RequestContext ctx, int organizationId, int complaintId, UpdateComplaintAssignmentRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageAssignments))
            return ServiceResults.Forbid();
        var assignmentErrors = UpdateComplaintAssignmentRequestValidator.Instance.Check(request);
        if (assignmentErrors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Assignment reason cannot exceed 500 characters.", errors = assignmentErrors });

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var complaint = await db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}")
            .SingleOrDefaultAsync(ct);
        if (complaint is null) return ServiceResults.NotFound();
        if (complaint.AnonymousContentPurgedAt != null) return ServiceResults.Forbid();

        if (request.AssignedToUserId is int targetUserId)
        {
            if (targetUserId == complaint.SubmittedByUserId)
                return ServiceResults.BadRequest(new { message = "A complainant cannot be assigned their own complaint." });
            var target = await db.OrganizationMemberships.AsNoTracking().Where(m =>
                m.OrganizationId == organizationId && m.UserId == targetUserId && m.IsActive &&
                m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed)
                .Select(m => new { m.Role }).SingleOrDefaultAsync(ct);
            if (target is null || !OrganizationRole.TryNormalize(target.Role, out var targetRole) ||
                targetRole != OrganizationRole.ComplaintHandler)
                return ServiceResults.BadRequest(new { message = "The assignee must be an active, email-confirmed ComplaintHandler in this organization." });
        }

        var previousAssigneeId = complaint.AssignedToUserId;
        if (previousAssigneeId == request.AssignedToUserId)
            return ServiceResults.Conflict(new { message = "The complaint is already assigned to the requested user." });

        var now = DateTime.UtcNow;
        complaint.AssignedToUserId = request.AssignedToUserId;
        complaint.UpdatedAt = now;
        var assignmentHistory = new ComplaintAssignmentHistory
        {
            OrganizationId = organizationId, ComplaintId = complaintId,
            PreviousAssigneeUserId = previousAssigneeId, AssignedToUserId = request.AssignedToUserId,
            AssignedByUserId = userId, Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            OccurredAt = now
        };
        db.ComplaintAssignmentHistory.Add(assignmentHistory);

        await db.SaveChangesAsync(ct);

        if (request.AssignedToUserId is int assigneeId &&
            assigneeId != userId)
        {
            await ComplaintNotificationProducer.QueueAssignedAsync(
                db, complaint, assigneeId, assignmentHistory.Id, ct);

            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new { complaint.Id, complaint.AssignedToUserId, complaint.UpdatedAt });
    }

    public async Task<ServiceResult> GetOrganizationsComplaintsAssignmentHistory(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
        var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints);
        var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints);
        var visible = await db.Complaints.AsNoTracking().AnyAsync(c => c.Id == complaintId && c.OrganizationId == organizationId &&
            (canViewAll || (canViewAssigned && c.AssignedToUserId == userId) || (canViewOwn && c.SubmittedByUserId == userId)), ct);
        if (!visible) return ServiceResults.NotFound();
        var history = await db.ComplaintAssignmentHistory.AsNoTracking().Where(h => h.OrganizationId == organizationId && h.ComplaintId == complaintId)
            .OrderByDescending(h => h.OccurredAt)
            .Select(h => new { h.Id, h.PreviousAssigneeUserId, PreviousAssignee = h.PreviousAssigneeUserId == null ? null : db.Users.Where(u => u.Id == h.PreviousAssigneeUserId).Select(u => u.FullName).FirstOrDefault(),
                h.AssignedToUserId, AssignedTo = h.AssignedToUserId == null ? null : db.Users.Where(u => u.Id == h.AssignedToUserId).Select(u => u.FullName).FirstOrDefault(),
                h.AssignedByUserId, AssignedBy = db.Users.Where(u => u.Id == h.AssignedByUserId).Select(u => u.FullName).FirstOrDefault(), h.Reason, h.OccurredAt })
            .ToListAsync(ct);
        return ServiceResults.Ok(history);
    }

    public async Task<ServiceResult> PatchOrganizationsComplaintsStatus(RequestContext ctx, int organizationId, int complaintId, UpdateComplaintStatusRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TransitionComplaints))
            return ServiceResults.Forbid();
        var statusErrors = UpdateComplaintStatusRequestValidator.Instance.Check(request);
        if (statusErrors.Count > 0)
            return ServiceResults.BadRequest(new { message = "The target state, reason, or resolution summary is invalid.", errors = statusErrors });

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var complaintQuery = db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}");
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints) &&
            OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
            complaintQuery = complaintQuery.Where(c => c.AssignedToUserId == userId);
        var complaint = await complaintQuery.SingleOrDefaultAsync(ct);
        if (complaint is null) return ServiceResults.NotFound();
        if (complaint.AnonymousContentPurgedAt != null) return ServiceResults.Forbid();
        if (complaint.WorkflowStateId is null) return ServiceResults.Conflict(new { message = "Complaint is not linked to a workflow state." });

        var currentState = await db.WorkflowStates.FirstOrDefaultAsync(s =>
            s.Id == complaint.WorkflowStateId && s.WorkflowDefinition.OrganizationId == organizationId && s.WorkflowDefinition.IsActive, ct);
        if (currentState is null) return ServiceResults.Conflict(new { message = "Complaint workflow state is invalid or its workflow is inactive." });

        var states = db.WorkflowStates.Where(s => s.WorkflowDefinitionId == currentState.WorkflowDefinitionId);
        var target = request.TargetStateId is int targetStateId
            ? await states.SingleOrDefaultAsync(s => s.Id == targetStateId, ct)
            : (await states.ToListAsync(ct)).FirstOrDefault(s => ComplaintWorkflowService.Normalize(s.Code) == ComplaintWorkflowService.Normalize(request.Status) || ComplaintWorkflowService.Normalize(s.Name) == ComplaintWorkflowService.Normalize(request.Status));
        if (target is null) return ServiceResults.BadRequest(new { message = "Target state does not exist in this workflow." });
        if (target.Name.Length > 50)
            return ServiceResults.Conflict(new { message = "The target state's display name exceeds the complaint status limit." });
        if (target.Id == currentState.Id) return ServiceResults.Conflict(new { message = "Complaint is already in the requested state." });
        var allowed = await db.WorkflowTransitions.AnyAsync(t => t.WorkflowDefinitionId == currentState.WorkflowDefinitionId &&
            t.FromStateId == currentState.Id && t.ToStateId == target.Id, ct);
        if (!allowed) return ServiceResults.Conflict(new { message = "Workflow transition is not allowed.", currentState = currentState.Name, requestedState = target.Name });

        var currentStage = ComplaintWorkflowService.Normalize(currentState.LifecycleStage);
        var targetStage = ComplaintWorkflowService.Normalize(target.LifecycleStage);
        if (currentStage is not ("ACTIVE" or "RESOLVED" or "CLOSED"))
            return ServiceResults.Conflict(new { message = "The current workflow state has an invalid lifecycle stage." });
        if (targetStage is not ("ACTIVE" or "RESOLVED" or "CLOSED"))
            return ServiceResults.Conflict(new { message = "The target workflow state has an invalid lifecycle stage." });
        if (targetStage == "CLOSED" && (currentStage != "RESOLVED" || complaint.ResolvedAt is null))
            return ServiceResults.Conflict(new { message = "A complaint must have a recorded resolution before it can be closed." });
        if (targetStage == "RESOLVED" && currentStage == "CLOSED")
            return ServiceResults.Conflict(new { message = "A closed complaint must be reopened before it can be resolved again." });
        if (targetStage == "RESOLVED" && string.IsNullOrWhiteSpace(request.ResolutionSummary))
            return ServiceResults.BadRequest(new { message = "A resolution summary is required when resolving a complaint." });
        var reopening = (currentStage is "RESOLVED" or "CLOSED") && targetStage == "ACTIVE";
        if (reopening && string.IsNullOrWhiteSpace(request.Reason))
            return ServiceResults.BadRequest(new { message = "A reason is required to reopen a complaint." });

        var now = DateTime.UtcNow;
        if (targetStage == "RESOLVED")
        {
            complaint.ResolvedAt = now;
            complaint.ResolvedByUserId = userId;
            complaint.ResolutionSummary = request.ResolutionSummary!.Trim();
            complaint.ClosedAt = null;
            complaint.ClosedByUserId = null;
        }
        else if (targetStage == "CLOSED")
        {
            complaint.ClosedAt = now;
            complaint.ClosedByUserId = userId;
        }
        else if (reopening)
        {
            complaint.LastReopenedAt = now;
            complaint.LastReopenedByUserId = userId;
            complaint.ResolvedAt = null;
            complaint.ResolvedByUserId = null;
            complaint.ResolutionSummary = null;
            complaint.ClosedAt = null;
            complaint.ClosedByUserId = null;
            await UnassignLeavingAssigneeAsync(complaint, userId, now, ct);
        }

        complaint.WorkflowStateId = target.Id;
        complaint.Status = target.Name;
        complaint.UpdatedAt = now;
        var lifecycleHistory = new ComplaintLifecycleHistory
        {
            OrganizationId = organizationId,
            ComplaintId = complaintId,
            FromWorkflowStateId = currentState.Id,
            ToWorkflowStateId = target.Id,
            ActorUserId = userId,
            EventType = reopening ? "Reopened" : targetStage == "RESOLVED" ? "Resolved" : targetStage == "CLOSED" ? "Closed" : "StateTransition",
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(),
            ResolutionSummary = targetStage == "RESOLVED" ? request.ResolutionSummary!.Trim() : null,
            OccurredAt = now
        };
        db.ComplaintLifecycleHistory.Add(lifecycleHistory);

        await ComplaintManagement.Application.Services.Sla.ComplaintSlaService
            .ApplyWorkflowTransitionAsync(
                db,
                complaint,
                reopening,
                targetStage == "RESOLVED",
                now,
                ct);

        await db.SaveChangesAsync(ct);

        if (complaint.SubmittedByUserId is int complainantId &&
            complainantId != userId)
        {
            await ComplaintNotificationProducer.QueueStatusChangedAsync(
                db, complaint, complainantId, lifecycleHistory.Id, ct);

            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new
        {
            complaint.Id, complaint.Status, WorkflowStateId = target.Id, WorkflowState = target.Name,
            target.LifecycleStage, complaint.Priority, complaint.ResolvedAt, complaint.ResolvedByUserId,
            complaint.ResolutionSummary, complaint.ClosedAt, complaint.ClosedByUserId,
            complaint.LastReopenedAt, complaint.LastReopenedByUserId, complaint.UpdatedAt
        });
    }

    // A reopened complaint must not sit with someone who has left the organization or is deleting their account.
    private async Task UnassignLeavingAssigneeAsync(Complaint complaint, int actorUserId, DateTime now, CancellationToken ct)
    {
        if (complaint.AssignedToUserId is not int assigneeId) return;
        var deleting = await db.Users.AnyAsync(u => u.Id == assigneeId && u.DeletionRequestedAt != null, ct);
        if (!deleting && await db.OrganizationMemberships.AnyAsync(m =>
                m.OrganizationId == complaint.OrganizationId && m.UserId == assigneeId && m.IsActive, ct))
            return;

        complaint.AssignedToUserId = null;
        db.ComplaintAssignmentHistory.Add(new ComplaintAssignmentHistory
        {
            OrganizationId = complaint.OrganizationId, ComplaintId = complaint.Id, PreviousAssigneeUserId = assigneeId,
            AssignedByUserId = actorUserId, Reason = deleting ? "The assignee's account is being deleted." : "The assignee is no longer a member.",
            OccurredAt = now
        });
    }

    public async Task<ServiceResult> PatchOrganizationsComplaintsPriority(RequestContext ctx, int organizationId, int complaintId, UpdateComplaintPriorityRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageComplaintPriority)) return ServiceResults.Forbid();
        var priorityErrors = UpdateComplaintPriorityRequestValidator.Instance.Check(request);
        if (priorityErrors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Select a valid priority and keep the reason within 500 characters.", errors = priorityErrors });
        ComplaintPriority.TryNormalize(request.Priority, out var priority);

        var priorityIsActive = await db.OrganizationPriorityOptions
            .Where(option => option.OrganizationId == organizationId && option.Priority == priority)
            .Select(option => (bool?)option.IsActive)
            .SingleOrDefaultAsync(ct);
        var query = db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}");
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints) &&
            OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
            query = query.Where(c => c.AssignedToUserId == userId);
        var complaint = await query.SingleOrDefaultAsync(ct);
        if (complaint is null) return ServiceResults.NotFound();
        if (complaint.AnonymousContentPurgedAt != null) return ServiceResults.Forbid();
        if (priorityIsActive == false)
            return ServiceResults.BadRequest(new { message = "This priority is disabled. Select an active priority." });
        if (complaint.Priority == priority) return ServiceResults.Conflict(new { message = "Complaint already has the requested priority." });
        var previous = complaint.Priority;
        var now = DateTime.UtcNow;
        complaint.Priority = priority;
        complaint.UpdatedAt = now;
        db.ComplaintPriorityHistory.Add(new ComplaintPriorityHistory
        {
            OrganizationId = organizationId, ComplaintId = complaintId,
            PreviousPriority = previous, NewPriority = priority, ChangedByUserId = userId,
            Reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim(), OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new { complaint.Id, complaint.Priority, complaint.UpdatedAt });
    }

    public async Task<ServiceResult> GetOrganizationsComplaintsLifecycleHistory(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        var visible = db.Complaints.AsNoTracking().Where(c => c.Id == complaintId && c.OrganizationId == organizationId);
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints))
        {
            if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints))
                visible = visible.Where(c => c.AssignedToUserId == userId);
            else if (OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints))
                visible = visible.Where(c => c.SubmittedByUserId == userId);
            else
                return ServiceResults.Forbid();
        }
        if (!await visible.AnyAsync(ct)) return ServiceResults.NotFound();
        var history = await db.ComplaintLifecycleHistory.AsNoTracking().Where(h => h.OrganizationId == organizationId && h.ComplaintId == complaintId)
            .OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.Id)
            .Select(h => new { h.Id, h.FromWorkflowStateId, FromState = h.FromWorkflowStateId == null ? null : db.WorkflowStates.Where(s => s.Id == h.FromWorkflowStateId).Select(s => s.Name).FirstOrDefault(),
                h.ToWorkflowStateId, ToState = db.WorkflowStates.Where(s => s.Id == h.ToWorkflowStateId).Select(s => s.Name).FirstOrDefault(),
                h.ActorUserId, Actor = db.Users.Where(u => u.Id == h.ActorUserId).Select(u => u.FullName).FirstOrDefault(),
                h.EventType, h.Reason, h.ResolutionSummary, h.OccurredAt })
            .ToListAsync(ct);
        return ServiceResults.Ok(history);
    }

    public async Task<ServiceResult> GetOrganizationsComplaintsPriorityHistory(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive && m.Organization.IsActive && m.User.IsActive, ct);
        if (membership is null) return ServiceResults.Forbid();
        var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
        var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints);
        var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints);
        var visible = await db.Complaints.AsNoTracking().AnyAsync(c => c.Id == complaintId && c.OrganizationId == organizationId &&
            (canViewAll || (canViewAssigned && c.AssignedToUserId == userId) || (canViewOwn && c.SubmittedByUserId == userId)), ct);
        if (!visible) return ServiceResults.NotFound();
        var history = await db.ComplaintPriorityHistory.AsNoTracking().Where(h => h.OrganizationId == organizationId && h.ComplaintId == complaintId)
            .OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.Id)
            .Select(h => new { h.Id, h.PreviousPriority, h.NewPriority, h.ChangedByUserId,
                ChangedBy = db.Users.Where(u => u.Id == h.ChangedByUserId).Select(u => u.FullName).FirstOrDefault(), h.Reason, h.OccurredAt })
            .ToListAsync(ct);
        return ServiceResults.Ok(history);
    }
}
