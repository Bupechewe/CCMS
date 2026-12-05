using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using static ComplaintManagement.Api.Controllers.ControllerHelpers;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ComplaintCommunicationController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/messages")]
    [Authorize]
    public async Task<IResult> GetOrganizationsComplaintsMessages(int organizationId, int complaintId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null) return Results.Forbid();
        var complaint = await db.Complaints.AsNoTracking().FirstOrDefaultAsync(c =>
            c.Id == complaintId && c.OrganizationId == organizationId, ct);
        if (complaint is null) return Results.NotFound();
        var canViewAll = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
        var canViewAssigned = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints)
            && complaint.AssignedToUserId == userId;
        var canViewOwn = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.TrackOwnComplaints)
            && complaint.SubmittedByUserId == userId;
        if (!canViewAll && !canViewAssigned && !canViewOwn) return Results.Forbid();

        var query = db.ComplaintMessages.AsNoTracking().Where(m =>
            m.OrganizationId == organizationId && m.ComplaintId == complaintId);
        if (!OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints) ||
            (!canViewAll && !canViewAssigned))
            query = query.Where(m => m.MessageType != "InternalNote");
        var rows = await query.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.MessageType, m.Body, m.CreatedAt,
                Author = m.AuthorUserId == null ? m.GuestAuthorName : db.Users.Where(u => u.Id == m.AuthorUserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        return Results.Ok(rows);
    }

    [HttpPost("organizations/{organizationId:int}/complaints/{complaintId:int}/messages")]
    [Authorize]
    public async Task<IResult> PostOrganizationsComplaintsMessages(int organizationId, int complaintId, [FromBody] CreateComplaintMessageRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
        var body = request.Body?.Trim();
        if (string.IsNullOrWhiteSpace(body) || body.Length > 5000)
            return Results.BadRequest(new { message = "Message body must contain 1–5000 characters." });
        var type = request.MessageType?.Trim();
        if (type is not ("PublicReply" or "InternalNote" or "ComplainantResponse"))
            return Results.BadRequest(new { message = "MessageType must be PublicReply, InternalNote, or ComplainantResponse." });

        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null) return Results.Forbid();
        // Lock the complaint before checking assignment and SLA state.
        // Workflow transitions use the same complaint-first lock order.
        await using var messageTransaction =
            await db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, ct);

        var complaint = await db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaintId} AND [OrganizationId] = {organizationId}")
            .SingleOrDefaultAsync(ct);

        if (complaint is null) return Results.NotFound();
        if (complaint.AnonymousContentPurgedAt != null) return Results.Forbid();

        var isStaff = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnAssignedComplaints);
        var isAdmin = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewOrganizationComplaints);
        var isAssignedHandler = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ViewAssignedComplaints)
            && complaint.AssignedToUserId == userId;
        var isOwnComplainant = OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.CommunicateOnOwnComplaints)
            && complaint.SubmittedByUserId == userId;

        if (type == "ComplainantResponse")
        {
            if (!isOwnComplainant) return Results.Forbid();
        }
        else
        {
            if (!isStaff || (!isAdmin && !isAssignedHandler)) return Results.Forbid();
            if (membership.Role.Equals("Complainant", StringComparison.OrdinalIgnoreCase)) return Results.Forbid();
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
        await messageTransaction.CommitAsync(ct);

        var authorName = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.FullName).SingleAsync(ct);
        return Results.Created($"/api/organizations/{organizationId}/complaints/{complaintId}/messages/{message.Id}",
            new { message.Id, message.MessageType, message.Body, message.CreatedAt, Author = authorName });
    }

    [HttpGet("public/complaints/{reference}/messages")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public async Task<IResult> GetPublicComplaintsMessages(string reference, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var complaint = await PublicComplaintAccess.VisibleComplaints(reference, HttpContext, db)
            .AsNoTracking().SingleOrDefaultAsync(ct);
        if (complaint is null) return Results.NotFound();
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
        var rows = await db.ComplaintMessages.AsNoTracking()
            .Where(m => m.ComplaintId == complaint.Id && m.OrganizationId == complaint.OrganizationId &&
                (m.MessageType == "PublicReply" || m.MessageType == "ComplainantResponse"))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Select(m => new { m.Id, m.MessageType, m.Body, m.CreatedAt,
                Author = m.AuthorUserId == null ? m.GuestAuthorName : db.Users.Where(u => u.Id == m.AuthorUserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        return Results.Ok(rows);
    }

    [HttpPost("public/complaints/{reference}/messages")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public async Task<IResult> PostPublicComplaintsMessages(string reference, [FromBody] CreateComplaintMessageRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var body = request.Body?.Trim();
        if (string.IsNullOrWhiteSpace(body) || body.Length > 5000)
            return Results.BadRequest(new { message = "Message body must contain 1–5000 characters." });
        if (!string.IsNullOrWhiteSpace(request.MessageType) && request.MessageType != "ComplainantResponse")
            return Results.BadRequest(new { message = "Complainants may only submit ComplainantResponse messages." });
        var visible = await PublicComplaintAccess.VisibleComplaints(reference, HttpContext, db).AsNoTracking()
            .Select(c => new { c.Id, c.OrganizationId }).SingleOrDefaultAsync(ct);
        if (visible is null) return Results.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {visible.Id} AND [OrganizationId] = {visible.OrganizationId}")
            .AsNoTracking().SingleAsync(ct);
        var complaint = await PublicComplaintAccess.VisibleComplaints(reference, HttpContext, db).SingleOrDefaultAsync(ct);
        if (complaint is null) return Results.NotFound();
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
        await transaction.CommitAsync(ct);
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        return Results.Created($"/api/public/complaints/{reference}/messages/{message.Id}",
            new { message.Id, message.MessageType, message.Body, message.CreatedAt, Author = authorName ?? guestName });
    }
}
