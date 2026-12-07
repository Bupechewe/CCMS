using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using ComplaintManagement.Infrastructure.Email;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Text;
using System.Text.Encodings.Web;
using static ComplaintManagement.Api.Controllers.ControllerHelpers;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class OrganizationMembershipsController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/members/{membershipId:int?}")]
    [Authorize]
    public async Task<IResult> GetOrganizationsMembers(int organizationId, int? membershipId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return Results.Forbid();

        var actorMembership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (actorMembership is null || !OrganizationRolePermissions.HasPermission(
            actorMembership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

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
            return member is null ? Results.NotFound() : Results.Ok(member);
        }

        return Results.Ok(await members.ToListAsync(ct));
    }

    [HttpPatch("organizations/{organizationId:int}/members/{membershipId:int}/role")]
    [Authorize]
    public async Task<IResult> PatchOrganizationsMembersRole(int organizationId, int membershipId, [FromBody] UpdateOrganizationMembershipRoleRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var errors = Validate(request);
        if (errors.Count > 0) return Results.ValidationProblem(errors);
        if (!OrganizationRole.TryNormalize(request.Role, out var requestedRole) ||
            requestedRole is OrganizationRole.Owner or OrganizationRole.LegacyMember)
            return Results.BadRequest(new { message = "The requested role cannot be assigned through this operation." });
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return Results.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return Results.NotFound();
        var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (actor is null || !OrganizationRolePermissions.HasPermission(
            actor.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();
        var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == membershipId && m.OrganizationId == organizationId, ct);
        if (target is null) return Results.NotFound();
        if (!target.IsActive) return Results.Conflict(new { message = "Reactivate the membership before changing its role." });
        if (target.UserId == actorUserId) return Results.Conflict(new { message = "You cannot change your own role. Use ownership transfer where applicable." });
        if (!OrganizationRolePermissions.CanManageRole(actor.Role, target.Role) ||
            !OrganizationRolePermissions.CanManageRole(actor.Role, requestedRole)) return Results.Forbid();
        if (string.Equals(target.Role, requestedRole, StringComparison.OrdinalIgnoreCase))
            return Results.Conflict(new { message = "The member already has this role." });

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
        return Results.Ok(new { membershipId = target.Id, target.UserId, previousRole, role = target.Role });
    }

    [HttpDelete("organizations/{organizationId:int}/members/{membershipId:int}")]
    [Authorize]
    public async Task<IResult> DeleteOrganizationsMembers(int organizationId, int membershipId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return Results.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return Results.NotFound();
        var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (actor is null || !OrganizationRolePermissions.HasPermission(
            actor.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();
        var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == membershipId && m.OrganizationId == organizationId, ct);
        if (target is null) return Results.NotFound();
        if (!target.IsActive) return Results.Conflict(new { message = "This membership is already inactive." });
        if (target.UserId == actorUserId || !OrganizationRolePermissions.CanManageRole(actor.Role, target.Role))
            return Results.Forbid();

        target.IsActive = false;
        var now = DateTime.UtcNow;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            TargetUserId = target.UserId, TargetEmail = target.User.Email,
            EventType = "MembershipDeactivated", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    [HttpPost("organizations/{organizationId:int}/members/{membershipId:int}/reactivate")]
    [Authorize]
    public async Task<IResult> PostOrganizationsMembersReactivate(int organizationId, int membershipId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return Results.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return Results.NotFound();
        var actor = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (actor is null || !OrganizationRolePermissions.HasPermission(
            actor.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();
        var target = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == membershipId && m.OrganizationId == organizationId, ct);
        if (target is null) return Results.NotFound();
        if (target.IsActive) return Results.Conflict(new { message = "This membership is already active." });
        if (target.UserId == actorUserId || !OrganizationRolePermissions.CanManageRole(actor.Role, target.Role))
            return Results.Forbid();
        if (!target.User.IsActive || !target.User.EmailConfirmed)
            return Results.Conflict(new { message = "The account must be active and email-confirmed before reactivation." });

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
        return Results.NoContent();
    }

    [HttpPost("organizations/{organizationId:int}/ownership/transfer")]
    [Authorize]
    public async Task<IResult> PostOrganizationsOwnershipTransfer(int organizationId, [FromBody] TransferOrganizationOwnershipRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var errors = Validate(request);
        if (errors.Count > 0) return Results.ValidationProblem(errors);
        var actorEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorEligible) return Results.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is null || !organization.IsActive) return Results.NotFound();
        var currentOwner = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive, ct);
        if (currentOwner is null || !string.Equals(currentOwner.Role, OrganizationRole.Owner, StringComparison.Ordinal))
            return Results.Forbid();
        var successor = await db.OrganizationMemberships.Include(m => m.User).FirstOrDefaultAsync(m =>
            m.Id == request.TargetMembershipId && m.OrganizationId == organizationId && m.IsActive, ct);
        if (successor is null) return Results.NotFound();
        if (successor.UserId == actorUserId) return Results.BadRequest(new { message = "The current Owner is already the owner." });
        if (!successor.User.IsActive || !successor.User.EmailConfirmed)
            return Results.Conflict(new { message = "The successor account must be active and email-confirmed." });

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
        return Results.Ok(new { organizationId, previousOwnerUserId = actorUserId,
            newOwnerUserId = successor.UserId, previousOwnerRole = currentOwner.Role,
            newOwnerRole = successor.Role });
    }

    [HttpPost("organizations/{organizationId:int}/invitations")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostOrganizationsInvitations(int organizationId, [FromBody] CreateOrganizationInvitationRequest request, [FromServices] IApplicationDbContext db, [FromServices] IEmailService emailService, [FromServices] IOptions<EmailOptions> emailOptions, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var errors = Validate(request);
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var actor = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actorUserId, ct);
        if (actor is null || !actor.IsActive || !actor.EmailConfirmed) return Results.Forbid();

        if (!OrganizationRole.TryNormalize(request.Role, out var role) ||
            role == OrganizationRole.Owner || role == OrganizationRole.LegacyMember)
            return Results.BadRequest(new { message = "The requested membership role is not assignable through invitations." });

        var email = request.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();
        var now = DateTime.UtcNow;
        var token = Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var tokenHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(token)));
        var invitation = new OrganizationInvitation
        {
            OrganizationId = organizationId,
            InvitedByUserId = actorUserId,
            Email = email,
            NormalizedEmail = normalizedEmail,
            Role = role,
            TokenHash = tokenHash,
            CreatedAt = now,
            ExpiresAt = now.AddDays(7)
        };

        await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct))
        {
            var organization = await db.LockOrganizationAsync(organizationId, ct);
            if (organization is not { IsActive: true }) return Results.Forbid();
            var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
                m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
                m.Organization.IsActive, ct);
            if (membership is null || !OrganizationRolePermissions.HasPermission(
                membership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

            if (!OrganizationRolePermissions.CanManageRole(membership.Role, role)) return Results.Forbid();

            var duplicate = await db.OrganizationInvitations.AnyAsync(i =>
                i.OrganizationId == organizationId && i.NormalizedEmail == normalizedEmail &&
                i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now, ct);
            if (duplicate) return Results.Conflict(new { message = "A pending invitation already exists for this email address." });

            db.OrganizationInvitations.Add(invitation);
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId,
                ActorUserId = actorUserId,
                EventType = "MembershipInvitationCreated",
                TargetEmail = email,
                OccurredAt = now
            });
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        var baseUrl = emailOptions.Value.VerificationBaseUrl.TrimEnd('/');
        var invitationUrl = $"{baseUrl}/accept-invitation#token={Uri.EscapeDataString(token)}";
        var safeName = HtmlEncoder.Default.Encode(actor.FullName);
        var safeOrgName = HtmlEncoder.Default.Encode((await db.Organizations.AsNoTracking()
            .Where(o => o.Id == organizationId).Select(o => o.Name).SingleAsync(ct)));
        var safeUrl = HtmlEncoder.Default.Encode(invitationUrl);
        try
        {
            await emailService.SendEmailAsync(email, $"Invitation to join {safeOrgName}",
                $"<p>Hello,</p><p>{safeName} has invited you to join <strong>{safeOrgName}</strong> as {HtmlEncoder.Default.Encode(role)}.</p>" +
                $"<p><a href=\"{safeUrl}\">Accept invitation</a></p><p>This invitation expires in 7 days. Sign in with the invited email address and verify it before accepting.</p>", ct);
        }
        catch (Exception) when (!ct.IsCancellationRequested)
        {
            await using var deliveryTransaction = await db.Database.BeginTransactionAsync(ct);
            await db.LockOrganizationAsync(organizationId, ct);
            var invalidatedAt = DateTime.UtcNow;
            var invalidated = await db.OrganizationInvitations
                .Where(i => i.Id == invitation.Id && i.OrganizationId == organizationId &&
                    i.AcceptedAt == null && i.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.RevokedAt, invalidatedAt), ct);
            if (invalidated == 0)
                return Results.Accepted();

            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId, ActorUserId = actorUserId,
                EventType = "MembershipInvitationDeliveryFailed", TargetEmail = email,
                OccurredAt = invalidatedAt
            });
            await db.SaveChangesAsync(ct);
            await deliveryTransaction.CommitAsync(ct);
            return Results.Problem(title: "Invitation could not be delivered.",
                detail: "The invitation was invalidated. Please try again later.", statusCode: 503);
        }

        return Results.Accepted($"/api/organizations/{organizationId}/invitations",
            new { message = "If the address is eligible, an invitation email has been sent.", expiresAt = invitation.ExpiresAt });
    }

    [HttpGet("organizations/{organizationId:int}/invitations")]
    [Authorize]
    public async Task<IResult> GetOrganizationsInvitations(int organizationId, bool? includeHistory, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var actorIsEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorIsEligible) return Results.Forbid();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(
            membership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

        var now = DateTime.UtcNow;
        var query = db.OrganizationInvitations.AsNoTracking().Where(i => i.OrganizationId == organizationId);
        if (includeHistory != true)
            query = query.Where(i => i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now);
        query = query.OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id);
        if (includeHistory == true) query = query.Take(50);
        var invitations = await query.Select(i => new
        {
            i.Id, i.Email, i.Role, i.CreatedAt, i.ExpiresAt, i.AcceptedAt,
            Status = i.AcceptedAt != null ? "Accepted" : i.RevokedAt != null ? "Revoked" : i.ExpiresAt <= now ? "Expired" : "Pending"
        }).ToListAsync(ct);
        return Results.Ok(invitations);
    }

    [HttpDelete("organizations/{organizationId:int}/invitations/{invitationId:int}")]
    [Authorize]
    public async Task<IResult> DeleteOrganizationsInvitations(int organizationId, int invitationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var actorUserId)) return Results.Unauthorized();
        var actorIsEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorIsEligible) return Results.Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true }) return Results.Forbid();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(
            membership.Role, OrganizationPermission.ManageMemberships)) return Results.Forbid();

        var invitation = await db.OrganizationInvitations.FirstOrDefaultAsync(i =>
            i.Id == invitationId && i.OrganizationId == organizationId &&
            i.AcceptedAt == null && i.RevokedAt == null, ct);
        if (invitation is null) return Results.NotFound();
        if (!OrganizationRolePermissions.CanManageRole(membership.Role, invitation.Role)) return Results.Forbid();
        var now = DateTime.UtcNow;
        invitation.RevokedAt = now;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = actorUserId,
            EventType = "MembershipInvitationRevoked", TargetEmail = invitation.Email,
            OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    [HttpPost("public/invitations/preview")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostPublicInvitationsPreview([FromBody] AcceptOrganizationInvitationRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var invitation = await InvitationAccess.Pending(db, request.Token, DateTime.UtcNow).AsNoTracking()
            .Select(i => new { Organization = i.Organization.Name, i.Role, i.NormalizedEmail, i.ExpiresAt })
            .SingleOrDefaultAsync(ct);
        if (invitation is null || !InvitationAccess.TryGetRole(invitation.Role, out var role))
            return Results.NotFound();

        bool? matchesAccount = HttpContext.User.Identity?.IsAuthenticated == true
            ? string.Equals(AccountSession.GetUser(HttpContext).NormalizedEmail, invitation.NormalizedEmail, StringComparison.Ordinal)
            : null;
        return Results.Ok(new { invitation.Organization, role, invitation.ExpiresAt, matchesAccount });
    }

    [HttpPost("organizations/invitations/accept")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public async Task<IResult> PostOrganizationsInvitationsAccept([FromBody] AcceptOrganizationInvitationRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
        var errors = Validate(request);
        if (errors.Count > 0) return Results.ValidationProblem(errors);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null || !user.IsActive || !user.EmailConfirmed) return Results.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;
        var invitation = await InvitationAccess.Pending(db, request.Token, now).FirstOrDefaultAsync(ct);
        if (invitation is null || !string.Equals(user.NormalizedEmail, invitation.NormalizedEmail, StringComparison.Ordinal))
            return Results.BadRequest(new { message = "Invalid or expired invitation." });
        var organization = await db.LockOrganizationAsync(invitation.OrganizationId, ct);
        if (organization is not { IsActive: true }) return Results.Conflict(new { message = "This organization is not accepting memberships." });

        now = DateTime.UtcNow;
        if (!InvitationAccess.TryGetRole(invitation.Role, out var role))
            return Results.BadRequest(new { message = "Invalid or expired invitation." });

        var consumed = await db.OrganizationInvitations.Where(i => i.Id == invitation.Id &&
            i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(i => i.AcceptedAt, now)
                .SetProperty(i => i.AcceptedByUserId, userId), ct);
        if (consumed != 1) return Results.Conflict(new { message = "This invitation has already been used." });

        var existing = await db.OrganizationMemberships.FirstOrDefaultAsync(m =>
            m.OrganizationId == invitation.OrganizationId && m.UserId == userId, ct);
        if (existing is null)
        {
            db.OrganizationMemberships.Add(new OrganizationMembership
            {
                OrganizationId = invitation.OrganizationId, UserId = userId,
                Role = role, JoinedAt = now, IsActive = true
            });
        }
        else if (existing.IsActive)
        {
            return Results.Conflict(new { message = "You already belong to this organization." });
        }
        else
        {
            existing.Role = role;
            existing.IsActive = true;
            existing.JoinedAt = now;
        }

        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = invitation.OrganizationId, ActorUserId = userId,
            TargetUserId = userId, EventType = existing is null ? "MembershipCreated" : "MembershipReactivated",
            TargetEmail = user.Email, OccurredAt = now
        });
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = invitation.OrganizationId, ActorUserId = userId, TargetUserId = userId,
            EventType = "MembershipInvitationAccepted", OccurredAt = now
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { message = "Invitation accepted.", organizationId = invitation.OrganizationId, role });
    }
}
