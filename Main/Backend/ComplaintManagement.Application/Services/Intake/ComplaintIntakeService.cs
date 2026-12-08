using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Idempotency;
using ComplaintManagement.Application.Validators;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Application.Services.Notifications;
using ComplaintManagement.Application.Services.Legal;
using ComplaintManagement.Application.Services;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;
using System.Security.Claims;
using System.Security.Cryptography;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Intake;

public interface IComplaintIntakeService
{
    Task<ServiceResult> GetOrganizationsComplaintSubmissionSettings(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> PutOrganizationsComplaintSubmissionSettings(RequestContext ctx, int organizationId, UpdateComplaintSubmissionSettingsRequest request, CancellationToken ct);
    Task<ServiceResult> PostPublicOrganizationsComplaints(RequestContext ctx, string slug, CreatePublicComplaintRequest request, CancellationToken ct);
    Task<ServiceResult> GetPublicComplaintsGuest(RequestContext ctx, string reference, CancellationToken ct);
    Task<ServiceResult> GetMeComplaints(RequestContext ctx, string reference, CancellationToken ct);
    Task<ServiceResult> PostPublicComplaintsGuestRevoke(RequestContext ctx, string reference, CancellationToken ct);
}

public sealed class ComplaintIntakeService(IApplicationDbContext db, IIdempotencyService idempotency) : IComplaintIntakeService
{
    public async Task<ServiceResult> GetOrganizationsComplaintSubmissionSettings(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.AsNoTracking().Include(m => m.Organization).FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageOrganization))
            return ServiceResults.Forbid();
        return ServiceResults.Ok(new
        {
            membership.Organization.AllowRegisteredSubmissions,
            membership.Organization.AllowGuestSubmissions,
            membership.Organization.AllowAnonymousSubmissions,
            membership.Organization.AnonymousRetentionDays
        });
    }

    public async Task<ServiceResult> PutOrganizationsComplaintSubmissionSettings(RequestContext ctx, int organizationId, UpdateComplaintSubmissionSettingsRequest request, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
        var membership = await db.OrganizationMemberships.Include(m => m.Organization).FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null || !OrganizationRolePermissions.HasPermission(membership.Role, OrganizationPermission.ManageOrganization))
            return ServiceResults.Forbid();

        var errors = UpdateComplaintSubmissionSettingsRequestValidator.Instance.Check(request);
        if (errors.Count > 0)
            return ServiceResults.BadRequest(new
            {
                message = request.AllowRegisteredSubmissions is null || request.AllowGuestSubmissions is null
                    ? "Both submission settings must be supplied."
                    : "Anonymous retention must be between 1 and 3650 days.",
                errors
            });

        membership.Organization.AllowRegisteredSubmissions = request.AllowRegisteredSubmissions!.Value;
        membership.Organization.AllowGuestSubmissions = request.AllowGuestSubmissions!.Value;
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
        return ServiceResults.Ok(new
        {
            membership.Organization.AllowRegisteredSubmissions,
            membership.Organization.AllowGuestSubmissions,
            membership.Organization.AllowAnonymousSubmissions,
            membership.Organization.AnonymousRetentionDays
        });
    }

    public async Task<ServiceResult> PostPublicOrganizationsComplaints(RequestContext ctx, string slug, CreatePublicComplaintRequest request, CancellationToken ct)
    {
        var textErrors = CreatePublicComplaintRequestValidator.Instance.Check(request);
        if (textErrors.Count > 0)
            return ServiceResults.BadRequest(new { message = "Subject (1–200 characters) and description (1–5000 characters) are required.", errors = textErrors });
        var subject = request.Subject.Trim();
        var description = request.Description.Trim();

        var organization = await db.Organizations.AsNoTracking().FirstOrDefaultAsync(o =>
            o.Slug == slug.ToLowerInvariant() && o.IsActive, ct);
        if (organization is null) return ServiceResults.NotFound();

        int? submittedByUserId = null;
        string? guestName = null;
        string? guestEmail = null;
        var mode = request.SubmissionMode?.Trim().ToLowerInvariant() ??
            (ctx.HasAuthorizationHeader ? "registered" : "guest");
        if (mode is not ("registered" or "guest" or "anonymous"))
            return ServiceResults.BadRequest(new { message = "SubmissionMode must be registered, guest, or anonymous." });
        if (!AllowsSubmission(organization, mode)) return ServiceResults.Forbid();

        if (mode == "registered")
        {
            if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
            var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);
            if (user is null || !user.IsActive || !user.EmailConfirmed) return ServiceResults.Forbid();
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
                return ServiceResults.BadRequest(new { message = "A valid guest name (1–200 characters) and email address are required." });
        }

        if (mode == "anonymous" && (request.GuestName is not null || request.GuestEmail is not null))
            return ServiceResults.BadRequest(new { message = "Anonymous submissions must omit the name and email fields." });

        // The response can carry a tracking credential, so neither it nor a replay may be cached.
        ctx.NoStore();
        return await idempotency.RunAsync(ctx, submittedByUserId is int submitter ? $"user:{submitter}" : $"public-form:{organization.Id}",
            new { operation = "public-complaint", organization = organization.Id, mode, request }, async attempt =>
        {
            if (request.CategoryId is <= 0 || request.DepartmentId is <= 0)
                return ServiceResults.BadRequest(new
                {
                    message = "CategoryId and DepartmentId must be positive when supplied."
                });

            if (request.CategoryId is int categoryId &&
                !await db.ComplaintCategories.AsNoTracking().AnyAsync(
                    c => c.Id == categoryId &&
                         c.OrganizationId == organization.Id &&
                         c.IsActive, ct))
                return ServiceResults.BadRequest(new
                {
                    message = "Selected category is invalid or inactive."
                });

            if (request.DepartmentId is int departmentId &&
                !await db.OrganizationDepartments.AsNoTracking().AnyAsync(
                    d => d.Id == departmentId &&
                         d.OrganizationId == organization.Id &&
                         d.IsActive, ct))
                return ServiceResults.BadRequest(new
                {
                    message = "Selected department is invalid or inactive."
                });

            await using var notificationTransaction = await db.Database.BeginTransactionAsync(ct);
            var lockedOrganization = await db.LockOrganizationAsync(organization.Id, ct);
            if (lockedOrganization is not { IsActive: true }) return ServiceResults.NotFound();
            if (!AllowsSubmission(lockedOrganization, mode))
                return ServiceResults.Forbid();
            // Read under the organization's lock, so a publication cannot slip between the check and the record.
            var terms = await LegalService.CurrentAsync(db, organization.Id, organization.Name, LegalKinds.Terms, ct);
            if (string.IsNullOrWhiteSpace(request.AcceptedTerms))
                return ServiceResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["acceptedTerms"] = ["Accept the terms to send your complaint."]
                });
            if (request.AcceptedTerms != terms.VersionKey)
                return ServiceResults.Conflict(new
                {
                    code = "terms_changed",
                    message = "The terms were updated while you were writing. Review them and send again."
                });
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
                SubmittedAt = DateTime.UtcNow,
                TermsVersion = terms.VersionKey,
                TermsAcceptedAt = DateTime.UtcNow
            };
            db.Complaints.Add(complaint);
            string? guestAccessToken = null;
            DateTime? guestAccessExpiresAt = null;
            if (submittedByUserId is null)
            {
                guestAccessToken = System.Buffers.Text.Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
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
            var created = new PublicComplaintCreatedResponse(
                complaint.PublicReference, organization.Name, complaint.CategoryId, complaint.DepartmentId,
                PublicComplaintAccess.StatusLabel(initialState.LifecycleStage, initialState.IsInitial),
                complaint.SubmittedAt, mode, guestAccessToken, guestAccessExpiresAt);
            await attempt.SaveAsync(201, null, created, ct);
            await notificationTransaction.CommitAsync(ct);

            return ServiceResults.Json(created, statusCode: 201);
        }, ct);
    }

    public async Task<ServiceResult> GetPublicComplaintsGuest(RequestContext ctx, string reference, CancellationToken ct)
    {
        ctx.NoStore();
        var complaint = await PublicComplaintAccess.CredentialComplaints(reference, ctx, db).AsNoTracking()
            .Select(c => new
            {
                c.Id, c.OrganizationId, c.IsAnonymous, c.PublicReference, c.Subject, c.Status,
                c.SubmittedAt, c.UpdatedAt, c.ResolvedAt, c.ClosedAt,
                Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
                Initial = c.CurrentState != null && c.CurrentState.IsInitial
            }).SingleOrDefaultAsync(ct);
        if (complaint is null) return ServiceResults.NotFound();
        await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
        return ServiceResults.Ok(new { complaint.PublicReference, complaint.Subject, complaint.SubmittedAt, complaint.UpdatedAt,
            Status = PublicComplaintAccess.StatusLabel(complaint.Stage, complaint.Initial,
                complaint.ResolvedAt, complaint.ClosedAt, complaint.Status) });
    }

    public async Task<ServiceResult> GetMeComplaints(RequestContext ctx, string reference, CancellationToken ct)
    {
        if (!TryGetUserId(ctx.User, out var userId)) return ServiceResults.Unauthorized();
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
        if (record is null) return ServiceResults.NotFound();
        ctx.NoStore();
        return ServiceResults.Ok(new { record.Reference, record.Subject, record.SubmittedAt, record.UpdatedAt,
            Status = PublicComplaintAccess.StatusLabel(record.Stage, record.Initial,
                record.ResolvedAt, record.ClosedAt, record.Status) });
    }

    public async Task<ServiceResult> PostPublicComplaintsGuestRevoke(RequestContext ctx, string reference, CancellationToken ct)
    {
        ctx.NoStore();
        var complaint = await PublicComplaintAccess.CredentialComplaints(reference, ctx, db).AsNoTracking()
            .SingleOrDefaultAsync(ct);
        if (complaint is null) return ServiceResults.NotFound();
        if (await OrganizationSuspension.IsSuspendedAsync(db, complaint.OrganizationId, ct))
            return OrganizationSuspension.ReadOnlyRefusal();

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Complaints.FromSql(
            $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaint.Id} AND [OrganizationId] = {complaint.OrganizationId}")
            .AsNoTracking().SingleAsync(ct);
        var now = DateTime.UtcNow;
        var revoked = await db.ComplaintGuestAccesses
            .Where(a => a.ComplaintId == complaint.Id && a.RevokedAt == null && a.ExpiresAt > now)
            .ExecuteUpdateAsync(setters => setters.SetProperty(a => a.RevokedAt, now), ct);
        if (revoked != 1) return ServiceResults.NotFound();
        PublicComplaintAccess.Audit(db, complaint, complaint.IsAnonymous
            ? "AnonymousComplaintAccessRevoked" : "GuestComplaintAccessRevoked");
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResults.NoContent();
    }
}
