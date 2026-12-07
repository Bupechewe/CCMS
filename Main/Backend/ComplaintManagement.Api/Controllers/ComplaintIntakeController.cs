using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;
using System.Security.Cryptography;
using static ComplaintManagement.Api.Controllers.ControllerHelpers;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ComplaintIntakeController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/complaint-submission-settings")]
    [Authorize]
    public async Task<IResult> GetOrganizationsComplaintSubmissionSettings(int organizationId, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().Include(m => m.Organization).FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageOrganization))
            return Results.Forbid();
        return Results.Ok(new
        {
            membership.Organization.AllowRegisteredSubmissions,
            membership.Organization.AllowGuestSubmissions,
            membership.Organization.AllowAnonymousSubmissions,
            membership.Organization.AnonymousRetentionDays
        });
    }

    [HttpPut("organizations/{organizationId:int}/complaint-submission-settings")]
    [Authorize]
    public async Task<IResult> PutOrganizationsComplaintSubmissionSettings(int organizationId, [FromBody] UpdateComplaintSubmissionSettingsRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
        var membership = await db.OrganizationMemberships.Include(m => m.Organization).FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageOrganization))
            return Results.Forbid();

        if (request.AllowRegisteredSubmissions is null || request.AllowGuestSubmissions is null)
            return Results.BadRequest(new { message = "Both submission settings must be supplied." });

        if (request.AnonymousRetentionDays is < 1 or > 3650)
            return Results.BadRequest(new { message = "Anonymous retention must be between 1 and 3650 days." });

        membership.Organization.AllowRegisteredSubmissions = request.AllowRegisteredSubmissions.Value;
        membership.Organization.AllowGuestSubmissions = request.AllowGuestSubmissions.Value;
        if (request.AllowAnonymousSubmissions is bool allowAnonymous)
            membership.Organization.AllowAnonymousSubmissions = allowAnonymous;
        if (request.AnonymousRetentionDays is int retentionDays)
            membership.Organization.AnonymousRetentionDays = retentionDays;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = userId,
            EventType = "ComplaintSubmissionSettingsUpdated", OccurredAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new
        {
            membership.Organization.AllowRegisteredSubmissions,
            membership.Organization.AllowGuestSubmissions,
            membership.Organization.AllowAnonymousSubmissions,
            membership.Organization.AnonymousRetentionDays
        });
    }

    [HttpPost("public/organizations/{slug}/complaints")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public async Task<IResult> PostPublicOrganizationsComplaints(string slug, [FromBody] CreatePublicComplaintRequest request, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        var subject = request.Subject?.Trim();
        var description = request.Description?.Trim();
        if (string.IsNullOrWhiteSpace(subject) || subject.Length > 200 ||
            string.IsNullOrWhiteSpace(description) || description.Length > 5000)
            return Results.BadRequest(new { message = "Subject (1–200 characters) and description (1–5000 characters) are required." });

        var organization = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(o =>
            o.Slug == slug.ToLowerInvariant() && o.IsActive, ct);
        if (organization is null) return Results.NotFound();

        int? submittedByUserId = null;
        string? guestName = null;
        string? guestEmail = null;
        var mode = request.SubmissionMode?.Trim().ToLowerInvariant() ??
            (HttpContext.Request.Headers.ContainsKey("Authorization") ? "registered" : "guest");
        if (mode is not ("registered" or "guest" or "anonymous"))
            return Results.BadRequest(new { message = "SubmissionMode must be registered, guest, or anonymous." });
        if (!AllowsSubmission(organization, mode)) return Results.Forbid();

        if (mode == "registered")
        {
            if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null || !user.IsActive || !user.EmailConfirmed) return Results.Forbid();
            submittedByUserId = userId;
        }
        else if (mode == "guest")
        {
            guestName = request.GuestName?.Trim();
            guestEmail = request.GuestEmail?.Trim();
            if (string.IsNullOrWhiteSpace(guestName) || guestName.Length > 200 ||
                string.IsNullOrWhiteSpace(guestEmail) || guestEmail.Length > 320 ||
                !MailAddress.TryCreate(guestEmail, out var parsedEmail) || parsedEmail is null ||
                !string.Equals(parsedEmail.Address, guestEmail, StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { message = "A valid guest name (1–200 characters) and email address are required." });
        }

        if (mode == "anonymous" && (request.GuestName is not null || request.GuestEmail is not null))
            return Results.BadRequest(new { message = "Anonymous submissions must omit the name and email fields." });

        if (request.CategoryId is <= 0 || request.DepartmentId is <= 0)
            return Results.BadRequest(new
            {
                message = "CategoryId and DepartmentId must be positive when supplied."
            });

        if (request.CategoryId is int categoryId &&
            !await db.ComplaintCategories.AsNoTracking().AnyAsync(
                c => c.Id == categoryId &&
                     c.OrganizationId == organization.Id &&
                     c.IsActive, ct))
            return Results.BadRequest(new
            {
                message = "Selected category is invalid or inactive."
            });

        if (request.DepartmentId is int departmentId &&
            !await db.OrganizationDepartments.AsNoTracking().AnyAsync(
                d => d.Id == departmentId &&
                     d.OrganizationId == organization.Id &&
                     d.IsActive, ct))
            return Results.BadRequest(new
            {
                message = "Selected department is invalid or inactive."
            });

        await using var notificationTransaction = await db.Database.BeginTransactionAsync(ct);
        var lockedOrganization = await db.LockOrganizationAsync(organization.Id, ct);
        if (lockedOrganization is not { IsActive: true }) return Results.NotFound();
        if (!AllowsSubmission(lockedOrganization, mode))
            return Results.Forbid();
        var initialState = await ComplaintWorkflowService.GetInitialStateAsync(db, organization.Id, ct);

        var complaint = new Complaint
        {
            OrganizationId = organization.Id,
            PublicReference = GenerateComplaintReference(),
            CategoryId = request.CategoryId,
            DepartmentId = request.DepartmentId,
            SubmittedByUserId = submittedByUserId,
            IsAnonymous = mode == "anonymous",
            GuestName = guestName,
            GuestEmail = guestEmail,
            Subject = subject,
            Description = description,
            CurrentState = initialState,
            Status = initialState.Name,
            SubmittedAt = DateTime.UtcNow
        };
        db.Complaints.Add(complaint);
        string? guestAccessToken = null;
        DateTime? guestAccessExpiresAt = null;
        if (submittedByUserId is null)
        {
            guestAccessToken = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
            var guestAccessCreatedAt = DateTime.UtcNow;
            guestAccessExpiresAt = guestAccessCreatedAt.AddDays(complaint.IsAnonymous ? Math.Min(30, lockedOrganization.AnonymousRetentionDays) : 30);
            db.ComplaintGuestAccesses.Add(new ComplaintGuestAccess
            {
                Complaint = complaint,
                TokenHash = PublicComplaintAccess.HashToken(guestAccessToken),
                CreatedAt = guestAccessCreatedAt,
                ExpiresAt = guestAccessExpiresAt.Value
            });
        }
        await db.SaveChangesAsync(ct);

        if (guestAccessToken is not null)
            PublicComplaintAccess.Audit(db, complaint, complaint.IsAnonymous
                ? "AnonymousComplaintAccessCreated" : "GuestComplaintAccessCreated");

        await ComplaintNotificationProducer.QueueSubmittedAsync(
            db, complaint, ct);

        await ComplaintManagement.Application.Services.Sla.ComplaintSlaService
            .QueueInitialCycleAsync(db, complaint, ct);

        await db.SaveChangesAsync(ct);
        await notificationTransaction.CommitAsync(ct);

        HttpContext.Response.Headers.CacheControl = "private, no-store";
        return Results.Json(new
        {
            reference = complaint.PublicReference,
            organization = organization.Name,
            complaint.CategoryId,
            complaint.DepartmentId,
            status = PublicComplaintAccess.StatusLabel(initialState.LifecycleStage, initialState.IsInitial),
            complaint.SubmittedAt,
            submissionMode = mode,
            guestAccessToken,
            guestAccessExpiresAt
        }, statusCode: StatusCodes.Status201Created);
    }

    [HttpGet("public/complaints/{reference}/guest")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public async Task<IResult> GetPublicComplaintsGuest(string reference, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var complaint = await PublicComplaintAccess.CredentialComplaints(reference, HttpContext, db).AsNoTracking()
            .Select(c => new
            {
                c.Id, c.OrganizationId, c.IsAnonymous, c.PublicReference, c.Subject, c.Status,
                c.SubmittedAt, c.UpdatedAt, c.ResolvedAt, c.ClosedAt,
                Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
                Initial = c.CurrentState != null && c.CurrentState.IsInitial
            }).SingleOrDefaultAsync(ct);
        if (complaint is null) return Results.NotFound();
        await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
        return Results.Ok(new { complaint.PublicReference, complaint.Subject, complaint.SubmittedAt, complaint.UpdatedAt,
            Status = PublicComplaintAccess.StatusLabel(complaint.Stage, complaint.Initial,
                complaint.ResolvedAt, complaint.ClosedAt, complaint.Status) });
    }

    [HttpGet("me/complaints/{reference}")]
    [Authorize]
    public async Task<IResult> GetMeComplaints(string reference, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(User, out var userId)) return Results.Unauthorized();
        var record = await db.Complaints.AsNoTracking()
            .Where(c => c.PublicReference == reference && c.SubmittedByUserId == userId &&
                c.SubmittedByUser!.IsActive && c.SubmittedByUser.EmailConfirmed)
            .Select(c => new
            {
                Reference = c.PublicReference, c.Subject, c.Status, c.SubmittedAt, c.UpdatedAt,
                c.ResolvedAt, c.ClosedAt, Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
                Initial = c.CurrentState != null && c.CurrentState.IsInitial
            })
            .SingleOrDefaultAsync(ct);
        if (record is null) return Results.NotFound();
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new { record.Reference, record.Subject, record.SubmittedAt, record.UpdatedAt,
            Status = PublicComplaintAccess.StatusLabel(record.Stage, record.Initial,
                record.ResolvedAt, record.ClosedAt, record.Status) });
    }

    [HttpPost("public/complaints/{reference}/guest/revoke")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public async Task<IResult> PostPublicComplaintsGuestRevoke(string reference, [FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var complaint = await PublicComplaintAccess.CredentialComplaints(reference, HttpContext, db).AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (complaint is null) return Results.NotFound();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaint.Id} AND [OrganizationId] = {complaint.OrganizationId}")
            .AsNoTracking().SingleAsync(ct);
        var now = DateTime.UtcNow;
        var revoked = await db.ComplaintGuestAccesses
            .Where(a => a.ComplaintId == complaint.Id && a.RevokedAt == null && a.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.RevokedAt, now), ct);
        if (revoked != 1) return Results.NotFound();
        PublicComplaintAccess.Audit(db, complaint, complaint.IsAnonymous
            ? "AnonymousComplaintAccessRevoked" : "GuestComplaintAccessRevoked");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
}
