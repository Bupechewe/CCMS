using ComplaintManagement.Application.Services.Idempotency;
using ComplaintManagement.Application.Mappings;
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
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Communication;

public interface IComplaintCommunicationService
{
    Task<ServiceResult> GetOrganizationsComplaintsMessages(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
    Task<ServiceResult> PostOrganizationsComplaintsMessages(RequestContext ctx, int organizationId, int complaintId, CreateComplaintMessageRequest request, CancellationToken ct);
    Task<ServiceResult> GetPublicComplaintsMessages(RequestContext ctx, string reference, CancellationToken ct);
    Task<ServiceResult> PostPublicComplaintsMessages(RequestContext ctx, string reference, CreateComplaintMessageRequest request, CancellationToken ct);
}

public sealed class ComplaintCommunicationService(IApplicationDbContext db, IIdempotencyService idempotency) : IComplaintCommunicationService
{
    public async Task<ServiceResult> GetOrganizationsComplaintsMessages(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null) return ServiceResults.Forbid();
        var complaint = await db.Complaints.AsNoTracking().FirstOrDefaultAsync(c =>
            c.Id == complaintId && c.OrganizationId == organizationId, ct);
        if (complaint is null) return ServiceResults.NotFound();
        var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
        var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints)
            && complaint.AssignedToUserId == userId;
        var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints)
            && complaint.SubmittedByUserId == userId;
        if (!canViewAll && !canViewAssigned && !canViewOwn) return ServiceResults.Forbid();

        var query = db.ComplaintMessages.AsNoTracking().Where(m =>
            m.OrganizationId == organizationId && m.ComplaintId == complaintId);
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints) ||
            (!canViewAll && !canViewAssigned))
            query = query.Where(m => m.MessageType != "InternalNote");
        var rows = await query.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.MessageType, m.Body, m.CreatedAt,
                Author = m.AuthorUserId == null ? m.GuestAuthorName : db.Users.Where(u => u.Id == m.AuthorUserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        return ServiceResults.Ok(rows);
    }

    public async Task<ServiceResult> PostOrganizationsComplaintsMessages(RequestContext ctx, int organizationId, int complaintId, CreateComplaintMessageRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var errors = CreateComplaintMessageRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Message body must contain 1–5000 characters.", errors });
        var body = request.Body.Trim();
        var type = request.MessageType?.Trim();
        if (type is not ("PublicReply" or "InternalNote" or "ComplainantResponse"))
            return ServiceResults.BadRequest(new { message = "MessageType must be PublicReply, InternalNote, or ComplainantResponse." });

        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null) return ServiceResults.Forbid();
        return await idempotency.RunAsync(ctx, $"user:{userId}",
            new { operation = "message", organizationId, complaintId, type, body }, async attempt =>
        {
            // Lock the complaint before checking assignment and SLA state.
            // Workflow transitions use the same complaint-first lock order.
            await using var messageTransaction =
                await db.Database.BeginTransactionAsync(
                    System.Data.IsolationLevel.Serializable, ct);

            var complaint = await db.Complaints.FromSql(
                $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}")
                .SingleOrDefaultAsync(ct);

            if (complaint is null) return ServiceResults.NotFound();
            if (complaint.AnonymousContentPurgedAt != null) return ServiceResults.Forbid();

            var isStaff = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints);
            var isAdmin = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
            var isAssignedHandler = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints)
                && complaint.AssignedToUserId == userId;
            var isOwnComplainant = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnOwnComplaints)
                && complaint.SubmittedByUserId == userId;

            if (type == "ComplainantResponse")
            {
                if (!isOwnComplainant) return ServiceResults.Forbid();
            }
            else
            {
                if (!isStaff || (!isAdmin && !isAssignedHandler)) return ServiceResults.Forbid();
                if (membership.Role.Equals("Complainant", StringComparison.OrdinalIgnoreCase)) return ServiceResults.Forbid();
            }

            var now = DateTime.UtcNow;
            var message = new ComplaintMessage { OrganizationId = organizationId, ComplaintId = complaintId,
                AuthorUserId = userId, MessageType = type, Body = body, CreatedAt = now };
            db.ComplaintMessages.Add(message);
            complaint.UpdatedAt = now;

            if (type == "PublicReply")
            {
                await ComplaintManagement.Application.Services.Sla.ComplaintSlaService
                    .RecordFirstResponseAsync(
                        db, organizationId, complaintId, now, ct);
            }

            await db.SaveChangesAsync(ct);

            // Internal notes notify nobody.
            if (type == "PublicReply")
                await ComplaintNotificationProducer.QueuePublicReplyAsync(db, complaint, message.Id, userId, ct);
            else if (type == "ComplainantResponse")
                await ComplaintNotificationProducer.QueueComplainantReplyAsync(db, complaint, message.Id, userId, ct);
            await db.SaveChangesAsync(ct);

            var authorName = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).SingleAsync(ct);
            var location = $"/api/organizations/{organizationId}/complaints/{complaintId}/messages/{message.Id}";
            var created = message.ToResponse(authorName);
            await attempt.SaveAsync(201, location, created, ct);
            await messageTransaction.CommitAsync(ct);

            return ServiceResults.Created(location, created);
        }, ct);
    }

    public async Task<ServiceResult> GetPublicComplaintsMessages(RequestContext ctx, string reference, CancellationToken ct)
    {
        var complaint = await PublicComplaintAccess.VisibleComplaints(reference, ctx, db)
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (complaint is null) return ServiceResults.NotFound();
        ctx.NoStore();
        await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
        var rows = await db.ComplaintMessages.AsNoTracking()
            .Where(m => m.ComplaintId == complaint.Id && m.OrganizationId == complaint.OrganizationId &&
                (m.MessageType == "PublicReply" || m.MessageType == "ComplainantResponse"))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.MessageType, m.Body, m.CreatedAt,
                Author = m.AuthorUserId == null ? m.GuestAuthorName : db.Users.Where(u => u.Id == m.AuthorUserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        return ServiceResults.Ok(rows);
    }

    public async Task<ServiceResult> PostPublicComplaintsMessages(RequestContext ctx, string reference, CreateComplaintMessageRequest request, CancellationToken ct)
    {
        var errors = CreateComplaintMessageRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Message body must contain 1–5000 characters.", errors });
        var body = request.Body.Trim();
        if (!string.IsNullOrWhiteSpace(request.MessageType) && request.MessageType != "ComplainantResponse")
            return ServiceResults.BadRequest(new { message = "Complainants may only submit ComplainantResponse messages." });
        var visible = await PublicComplaintAccess.VisibleComplaints(reference, ctx, db).AsNoTracking()
            .Select(c => new { c.Id, c.OrganizationId }).SingleOrDefaultAsync(ct);
        if (visible is null) return ServiceResults.NotFound();

        ctx.NoStore();
        if (await OrganizationSuspension.IsSuspendedAsync(db, visible.OrganizationId, ct))
            return OrganizationSuspension.ReadOnlyRefusal();
        return await idempotency.RunAsync(ctx, PublicComplaintAccess.RetryScope(ctx),
            new { operation = "public-message", reference, body }, async attempt =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.Complaints.FromSql(
                $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {visible.Id} AND [OrganizationId] = {visible.OrganizationId}")
                .AsNoTracking().SingleAsync(ct);
            var complaint = await PublicComplaintAccess.VisibleComplaints(reference, ctx, db).SingleOrDefaultAsync(ct);
            if (complaint is null) return ServiceResults.NotFound();
            var authorUserId = complaint.SubmittedByUserId;
            var authorName = await db.Users.AsNoTracking().Where(u => u.Id == authorUserId)
                .Select(u => u.FullName).SingleOrDefaultAsync(ct);
            var guestName = authorUserId is null ? complaint.GuestName : null;
            var now = DateTime.UtcNow;
            var message = new ComplaintMessage { OrganizationId = complaint.OrganizationId, ComplaintId = complaint.Id,
                AuthorUserId = authorUserId, GuestAuthorName = guestName, MessageType = "ComplainantResponse", Body = body, CreatedAt = now };
            db.ComplaintMessages.Add(message);
            complaint.UpdatedAt = now;
            if (complaint.IsAnonymous)
                PublicComplaintAccess.Audit(db, complaint, "AnonymousComplaintResponseCreated");
            await db.SaveChangesAsync(ct);
            await ComplaintNotificationProducer.QueueComplainantReplyAsync(db, complaint, message.Id, authorUserId, ct);
            await db.SaveChangesAsync(ct);
            var location = $"/api/public/complaints/{reference}/messages/{message.Id}";
            var created = message.ToResponse(authorName ?? guestName);
            await attempt.SaveAsync(201, location, created, ct);
            await transaction.CommitAsync(ct);
            return ServiceResults.Created(location, created);
        }, ct);
    }
}
