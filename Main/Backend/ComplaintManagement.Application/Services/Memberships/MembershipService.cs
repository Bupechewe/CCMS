using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Memberships;

public interface IMembershipService
{
    Task<ServiceResult> GetOrganizationsMembers(RequestContext ctx, int organizationId, int? membershipId, CancellationToken ct);
    Task<ServiceResult> PatchOrganizationsMembersRole(RequestContext ctx, int organizationId, int membershipId, UpdateOrganizationMembershipRoleRequest request, CancellationToken ct);
    Task<ServiceResult> DeleteOrganizationsMembers(RequestContext ctx, int organizationId, int membershipId, CancellationToken ct);
    Task<ServiceResult> PostOrganizationsMembersReactivate(RequestContext ctx, int organizationId, int membershipId, CancellationToken ct);
    Task<ServiceResult> PostOrganizationsOwnershipTransfer(RequestContext ctx, int organizationId, TransferOrganizationOwnershipRequest request, CancellationToken ct);
}

public sealed class MembershipService(IApplicationDbContext db) : IMembershipService
{
    public async Task<ServiceResult> GetOrganizationsMembers(RequestContext ctx, int organizationId, int? membershipId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return ServiceResults.Forbid();

        var actorMembership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (actorMembership is null || !OrganizationRolePermissions.HasPermission(
            actorMembership.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();

        var members = db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId)
            .OrderBy(m => m.JoinedAt)
            .Select(m => new
            {
                membershipId = m.Id,
                userId = m.UserId,
                fullName = m.User.FullName,
                email = m.User.Email,
                role = m.Role,
                isActive = m.IsActive,
                joinedAt = m.JoinedAt
            });
        if (membershipId is int id)
        {
            var member = await members.SingleOrDefaultAsync(m => m.membershipId == id, ct);
            return member is null ? ServiceResults.NotFound() : ServiceResults.Ok(member);
        }

        return ServiceResults.Ok(await members.ToListAsync(ct));
    }

    public async Task<ServiceResult> PatchOrganizationsMembersRole(RequestContext ctx, int organizationId, int membershipId, UpdateOrganizationMembershipRoleRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var errors = UpdateOrganizationMembershipRoleRequestValidator.Instance.Check(request);
        if (errors.Count > 0) return ServiceResults.ValidationProblem(errors);
        if (!OrganizationRole.TryNormalize(request.Role, out var requestedRole) ||
            requestedRole is OrganizationRole.Owner or OrganizationRole.LegacyMember)
            return ServiceResults.BadRequest(new { message = "The requested role cannot be assigned through this operation." });
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return ServiceResults.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return ServiceResults.NotFound();
        var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (actor is null || !OrganizationRolePermissions.HasPermission(
            actor.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();
        var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == membershipId && m.OrganizationId == organizationId, ct);
        if (target is null) return ServiceResults.NotFound();
        if (!target.IsActive) return ServiceResults.Conflict(new { message = "Reactivate the membership before changing its role." });
        if (target.UserId == actorUserId) return ServiceResults.Conflict(new { message = "You cannot change your own role. Use ownership transfer where applicable." });
        if (!OrganizationRolePermissions.CanManageRole(actor.Role, target.Role) ||
            !OrganizationRolePermissions.CanManageRole(actor.Role, requestedRole)) return ServiceResults.Forbid();
        if (string.Equals(target.Role, requestedRole, StringComparison.OrdinalIgnoreCase))
            return ServiceResults.Conflict(new { message = "The member already has this role." });

        var previousRole = target.Role;
        target.Role = requestedRole;
        var now = DateTime.UtcNow;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            TargetUserId = target.UserId, TargetEmail = target.User.Email,
            EventType = "MembershipRoleChanged", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new { membershipId = target.Id, target.UserId, previousRole, role = target.Role });
    }

    public async Task<ServiceResult> DeleteOrganizationsMembers(RequestContext ctx, int organizationId, int membershipId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return ServiceResults.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return ServiceResults.NotFound();
        var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (actor is null || !OrganizationRolePermissions.HasPermission(
            actor.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();
        var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == membershipId && m.OrganizationId == organizationId, ct);
        if (target is null) return ServiceResults.NotFound();
        if (!target.IsActive) return ServiceResults.Conflict(new { message = "This membership is already inactive." });
        if (target.UserId == actorUserId || !OrganizationRolePermissions.CanManageRole(actor.Role, target.Role))
            return ServiceResults.Forbid();

        target.IsActive = false;
        var now = DateTime.UtcNow;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            TargetUserId = target.UserId, TargetEmail = target.User.Email,
            EventType = "MembershipDeactivated", OccurredAt = now
        });
        await UnassignOpenComplaintsAsync(organizationId, target.UserId, actorUserId, now, ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }

    // Nobody outside the organization may be left holding its work. Saves the removal too, because the
    // notifications are addressed to whoever is an administrator afterwards.
    private async Task UnassignOpenComplaintsAsync(
        int organizationId, int removedUserId, int actorUserId, DateTime now, CancellationToken ct)
    {
        var complaints = await db.Complaints.OpenAndAssignedTo(removedUserId)
            .Where(c => c.OrganizationId == organizationId)
            .ToListAsync(ct);
        var unassigned = new List<(Complaint Complaint, ComplaintAssignmentHistory History)>();
        foreach (var complaint in complaints)
        {
            complaint.AssignedToUserId = null;
            complaint.UpdatedAt = now;
            var history = new ComplaintAssignmentHistory
            {
                OrganizationId = organizationId, ComplaintId = complaint.Id, PreviousAssigneeUserId = removedUserId,
                AssignedByUserId = actorUserId, Reason = "The assignee was removed from the organization.", OccurredAt = now
            };
            db.ComplaintAssignmentHistory.Add(history);
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId, ActorUserId = actorUserId, TargetUserId = removedUserId,
                TargetComplaintId = complaint.Id, EventType = NotificationEvents.Unassigned, OccurredAt = now
            });
            unassigned.Add((complaint, history));
        }

        await db.SaveChangesAsync(ct);
        if (unassigned.Count == 0) return;

        var administrators = await ComplaintNotificationProducer.AdministratorIdsAsync(db, organizationId, ct);
        foreach (var (complaint, history) in unassigned)
            await ComplaintNotificationProducer.QueueUnassignedAsync(db, complaint, administrators, history.Id, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<ServiceResult> PostOrganizationsMembersReactivate(RequestContext ctx, int organizationId, int membershipId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return ServiceResults.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return ServiceResults.NotFound();
        var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (actor is null || !OrganizationRolePermissions.HasPermission(
            actor.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();
        var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == membershipId && m.OrganizationId == organizationId, ct);
        if (target is null) return ServiceResults.NotFound();
        if (target.IsActive) return ServiceResults.Conflict(new { message = "This membership is already active." });
        if (target.UserId == actorUserId || !OrganizationRolePermissions.CanManageRole(actor.Role, target.Role))
            return ServiceResults.Forbid();
        if (!target.User.IsActive || !target.User.EmailConfirmed)
            return ServiceResults.Conflict(new { message = "The account must be active and email-confirmed before reactivation." });

        target.IsActive = true;
        target.JoinedAt = DateTime.UtcNow;
        var now = DateTime.UtcNow;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            TargetUserId = target.UserId, TargetEmail = target.User.Email,
            EventType = "MembershipReactivated", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> PostOrganizationsOwnershipTransfer(RequestContext ctx, int organizationId, TransferOrganizationOwnershipRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var errors = TransferOrganizationOwnershipRequestValidator.Instance.Check(request);
        if (errors.Count > 0) return ServiceResults.ValidationProblem(errors);
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return ServiceResults.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return ServiceResults.NotFound();
        var currentOwner = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (currentOwner is null || !string.Equals(currentOwner.Role, OrganizationRole.Owner, StringComparison.Ordinal))
            return ServiceResults.Forbid();
        var successor = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == request.TargetMembershipId && m.OrganizationId == organizationId && m.IsActive, ct);
        if (successor is null) return ServiceResults.NotFound();
        if (successor.UserId == actorUserId) return ServiceResults.BadRequest(new { message = "The current Owner is already the owner." });
        if (!successor.User.IsActive || !successor.User.EmailConfirmed)
            return ServiceResults.Conflict(new { message = "The successor account must be active and email-confirmed." });

        // Normalize any pre-existing duplicate active Owners as part of the same
        // transfer so the organization exits this operation with exactly one active Owner.
        var additionalOwners = await db.OrganizationMemberships.Include(m => m.User).Where(m =>
            m.OrganizationId == organizationId && m.IsActive && m.Role == OrganizationRole.Owner &&
            m.UserId != actorUserId && m.UserId != successor.UserId).ToListAsync(ct);
        currentOwner.Role = OrganizationRole.Administrator;
        foreach (var additionalOwner in additionalOwners)
        {
            additionalOwner.Role = OrganizationRole.Administrator;
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId, ActorUserId = actorUserId,
                TargetUserId = additionalOwner.UserId, TargetEmail = additionalOwner.User.Email,
                EventType = "OrganizationOwnershipRoleAdjusted", OccurredAt = DateTime.UtcNow
            });
        }
        successor.Role = OrganizationRole.Owner;
        var now = DateTime.UtcNow;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            TargetUserId = successor.UserId, TargetEmail = successor.User.Email,
            EventType = "OrganizationOwnershipTransferred", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.Ok(new { organizationId, previousOwnerUserId = actorUserId,
            newOwnerUserId = successor.UserId, previousOwnerRole = currentOwner.Role,
            newOwnerRole = successor.Role });
    }
}
