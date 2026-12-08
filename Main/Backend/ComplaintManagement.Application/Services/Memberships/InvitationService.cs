using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Memberships;

public interface IInvitationService
{
    Task<ServiceResult> PostOrganizationsInvitations(RequestContext ctx, int organizationId, CreateOrganizationInvitationRequest request, CancellationToken ct);
    Task<ServiceResult> GetOrganizationsInvitations(RequestContext ctx, int organizationId, bool? includeHistory, CancellationToken ct);
    Task<ServiceResult> DeleteOrganizationsInvitations(RequestContext ctx, int organizationId, int invitationId, CancellationToken ct);
    Task<ServiceResult> PostPublicInvitationsPreview(RequestContext ctx, AcceptOrganizationInvitationRequest request, CancellationToken ct);
    Task<ServiceResult> PostOrganizationsInvitationsAccept(RequestContext ctx, AcceptOrganizationInvitationRequest request, CancellationToken ct);
}

public sealed class InvitationService(IApplicationDbContext db, IEmailService emailService, IOptions<EmailOptions> emailOptions) : IInvitationService
{
    public async Task<ServiceResult> PostOrganizationsInvitations(RequestContext ctx, int organizationId, CreateOrganizationInvitationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var errors = CreateOrganizationInvitationRequestValidator.Instance.Check(request);
        if (errors.Count > 0) return ServiceResults.ValidationProblem(errors);

        var actor = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == actorUserId, ct);
        if (actor is null || !actor.IsActive || !actor.EmailConfirmed) return ServiceResults.Forbid();

        if (!OrganizationRole.TryNormalize(request.Role, out var role) ||
            role == OrganizationRole.Owner || role == OrganizationRole.LegacyMember)
            return ServiceResults.BadRequest(new { message = "The requested membership role is not assignable through invitations." });

        var email = request.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();
        var now = DateTime.UtcNow;
        var token = System.Buffers.Text.Base64Url.EncodeToString(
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
            if (organization is not { IsActive: true }) return ServiceResults.Forbid();
            var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
                m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
                m.Organization.IsActive, ct);
            if (membership is null || !OrganizationRolePermissions.HasPermission(
                membership.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();

            if (!OrganizationRolePermissions.CanManageRole(membership.Role, role)) return ServiceResults.Forbid();

            var duplicate = await db.OrganizationInvitations.AnyAsync(i =>
                i.OrganizationId == organizationId && i.NormalizedEmail == normalizedEmail &&
                i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now, ct);
            if (duplicate) return ServiceResults.Conflict(new { message = "A pending invitation already exists for this email address." });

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
                return ServiceResults.Accepted();

            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = organizationId, ActorUserId = actorUserId,
                EventType = "MembershipInvitationDeliveryFailed", TargetEmail = email,
                OccurredAt = invalidatedAt
            });
            await db.SaveChangesAsync(ct);
            await deliveryTransaction.CommitAsync(ct);
            return ServiceResults.Problem(title: "Invitation could not be delivered.",
                detail: "The invitation was invalidated. Please try again later.", statusCode: 503);
        }

        return ServiceResults.Accepted($"/api/organizations/{organizationId}/invitations",
            new { message = "If the address is eligible, an invitation email has been sent.", expiresAt = invitation.ExpiresAt });
    }

    public async Task<ServiceResult> GetOrganizationsInvitations(RequestContext ctx, int organizationId, bool? includeHistory, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var actorIsEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorIsEligible) return ServiceResults.Forbid();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(
            membership.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();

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
        return ServiceResults.Ok(invitations);
    }

    public async Task<ServiceResult> DeleteOrganizationsInvitations(RequestContext ctx, int organizationId, int invitationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var actorUserId)) return ServiceResults.Unauthorized();
        var actorIsEligible = await db.Users.AsNoTracking().AnyAsync(u =>
            u.Id == actorUserId && u.IsActive && u.EmailConfirmed, ct);
        if (!actorIsEligible) return ServiceResults.Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var organization = await db.LockOrganizationAsync(organizationId, ct);
        if (organization is not { IsActive: true }) return ServiceResults.Forbid();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == actorUserId && m.IsActive &&
            m.Organization.IsActive, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(
            membership.Role, OrganizationPermission.ManageMemberships)) return ServiceResults.Forbid();

        var invitation = await db.OrganizationInvitations.FirstOrDefaultAsync(i =>
            i.Id == invitationId && i.OrganizationId == organizationId &&
            i.AcceptedAt == null && i.RevokedAt == null, ct);
        if (invitation is null) return ServiceResults.NotFound();
        if (!OrganizationRolePermissions.CanManageRole(membership.Role, invitation.Role)) return ServiceResults.Forbid();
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
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> PostPublicInvitationsPreview(RequestContext ctx, AcceptOrganizationInvitationRequest request, CancellationToken ct)
    {
        ctx.NoStore();
        var invitation = await InvitationAccess.Pending(db, request.Token, DateTime.UtcNow).AsNoTracking()
            .Select(i => new { Organization = i.Organization.Name, i.Role, i.NormalizedEmail, i.ExpiresAt })
            .SingleOrDefaultAsync(ct);
        if (invitation is null || !InvitationAccess.TryGetRole(invitation.Role, out var role))
            return ServiceResults.NotFound();

        bool? matchesAccount = ctx.User.Identity?.IsAuthenticated == true
            ? string.Equals(ctx.AccountUser!.NormalizedEmail, invitation.NormalizedEmail, StringComparison.Ordinal)
            : null;
        return ServiceResults.Ok(new { invitation.Organization, role, invitation.ExpiresAt, matchesAccount });
    }

    public async Task<ServiceResult> PostOrganizationsInvitationsAccept(RequestContext ctx, AcceptOrganizationInvitationRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var errors = AcceptOrganizationInvitationRequestValidator.Instance.Check(request);
        if (errors.Count > 0) return ServiceResults.ValidationProblem(errors);
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        // A platform administration account never belongs to an organization.
        if (user is null || !user.IsActive || !user.EmailConfirmed || user.IsPlatformAccount) return ServiceResults.Forbid();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;
        var invitation = await InvitationAccess.Pending(db, request.Token, now).FirstOrDefaultAsync(ct);
        if (invitation is null || !string.Equals(user.NormalizedEmail, invitation.NormalizedEmail, StringComparison.Ordinal))
            return ServiceResults.BadRequest(new { message = "Invalid or expired invitation." });
        var organization = await db.LockOrganizationAsync(invitation.OrganizationId, ct);
        if (organization is not { IsActive: true }) return ServiceResults.Conflict(new { message = "This organization is not accepting memberships." });

        now = DateTime.UtcNow;
        if (!InvitationAccess.TryGetRole(invitation.Role, out var role))
            return ServiceResults.BadRequest(new { message = "Invalid or expired invitation." });

        var consumed = await db.OrganizationInvitations.Where(i => i.Id == invitation.Id &&
            i.AcceptedAt == null && i.RevokedAt == null && i.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(i => i.AcceptedAt, now)
                .SetProperty(i => i.AcceptedByUserId, userId), ct);
        if (consumed != 1) return ServiceResults.Conflict(new { message = "This invitation has already been used." });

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
            return ServiceResults.Conflict(new { message = "You already belong to this organization." });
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
        return ServiceResults.Ok(new { message = "Invitation accepted.", organizationId = invitation.OrganizationId, role });
    }
}
