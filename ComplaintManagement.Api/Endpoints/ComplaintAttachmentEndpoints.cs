using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using ComplaintManagement.Api.Attachments;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class ComplaintAttachmentEndpoints
{
    private const long MaximumRequestBytes = AttachmentFilePolicy.MaximumFileSizeBytes + 64 * 1024;

    public static WebApplication MapComplaintAttachmentEndpoints(this WebApplication app)
    {
        var staff = app.MapGroup("/api/organizations/{organizationId:int}/complaints/{complaintId:int}/attachments")
            .RequireAuthorization().RequireRateLimiting("attachments").WithTags("Complaint Attachments");
        staff.MapGet("", ListStaffAsync);
        staff.MapPost("", UploadStaffAsync);
        staff.MapGet("/{attachmentId:long}/download", DownloadStaffAsync);
        staff.MapDelete("/{attachmentId:long}", DeleteStaffAsync);

        var publicGroup = app.MapGroup("/api/public/complaints/{reference}/attachments")
            .AllowAnonymous().RequireRateLimiting("public-intake").WithTags("Complaint Attachments");
        publicGroup.MapGet("", ListPublicAsync);
        publicGroup.MapPost("", UploadPublicAsync);
        publicGroup.MapGet("/{attachmentId:long}", DownloadPublicAsync);
        publicGroup.MapDelete("/{attachmentId:long}", DeletePublicAsync);
        return app;
    }

    private static async Task<IResult> ListStaffAsync(
        int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, principal, db, ct);
        if (access.Error is not null) return access.Error;
        var query = db.ComplaintAttachments.AsNoTracking()
            .Where(a => a.OrganizationId == organizationId && a.ComplaintId == complaintId && a.DeletedAt == null && a.PurgedAt == null);
        if (!access.IsStaff) query = query.Where(a => a.Visibility == "Public");
        var rows = await query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.Sha256Hash, a.Visibility,
                a.CreatedAt, a.UploadedByUserId, UploadedBy = a.UploadedByUserId == null ? null : db.Users.Where(u => u.Id == a.UploadedByUserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> UploadStaffAsync(
        int organizationId, int complaintId, HttpRequest request, ClaimsPrincipal principal,
        ComplaintDbContext db, IAttachmentStorage storage, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, principal, db, ct);
        if (access.Error is not null) return access.Error;
        if (!access.IsStaff && !access.IsComplainant) return Results.Forbid();

        var visibility = request.Query["visibility"].ToString();
        if (string.IsNullOrWhiteSpace(visibility)) visibility = "Public";
        if (visibility is not ("Public" or "Internal"))
            return Results.BadRequest(new { message = "Visibility must be Public or Internal." });
        if (visibility == "Internal" && !access.IsStaff)
            return Results.Forbid();

        var formResult = await ReadSingleFileAsync(request, ct);
        if (formResult.Error is not null) return formResult.Error;
        var file = formResult.File!;
        StoredAttachment stored;
        try
        {
            await using var stream = file.OpenReadStream();
            stored = await storage.SaveAsync(stream, file.FileName, ct);
        }
        catch (AttachmentValidationException ex)
        {
            return Results.BadRequest(new { message = ex.Message });
        }
        catch (IOException)
        {
            return Results.Problem(title: "Attachment storage is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(title: "Attachment storage is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // Re-check membership, account state and current assignment after the upload has been buffered.
        var handedOffToPersistence = false;
        try
        {
            access = await GetStaffAccessAsync(organizationId, complaintId, principal, db, ct);
            if (access.Error is not null || (!access.IsStaff && !access.IsComplainant) || (visibility == "Internal" && !access.IsStaff))
            {
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                return access.Error ?? Results.Forbid();
            }

            handedOffToPersistence = true;
            return await PersistAttachmentAsync(access.Complaint!, access.UserId, stored, visibility,
                $"/api/organizations/{organizationId}/complaints/{complaintId}/attachments", "/download", null, db, storage, ct);
        }
        catch
        {
            if (!handedOffToPersistence)
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
    }

    private static async Task<IResult> DownloadStaffAsync(
        int organizationId, int complaintId, long attachmentId, ClaimsPrincipal principal,
        ComplaintDbContext db, IAttachmentStorage storage, HttpContext context, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, principal, db, ct);
        if (access.Error is not null) return access.Error;
        var attachment = await db.ComplaintAttachments.AsNoTracking().FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.OrganizationId == organizationId && a.ComplaintId == complaintId &&
            a.DeletedAt == null && a.PurgedAt == null, ct);
        if (attachment is null) return Results.NotFound();
        if (attachment.Visibility == "Internal" && !access.IsStaff) return Results.NotFound();
        return await DownloadAsync(attachment, storage, context, ct);
    }

    private static async Task<IResult> DeleteStaffAsync(
        int organizationId, int complaintId, long attachmentId, string? reason,
        ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, principal, db, ct);
        if (access.Error is not null) return access.Error;
        if (reason?.Length > 500) return Results.BadRequest(new { message = "Deletion reason cannot exceed 500 characters." });
        var attachment = await db.ComplaintAttachments.FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.OrganizationId == organizationId && a.ComplaintId == complaintId && a.DeletedAt == null, ct);
        if (attachment is null) return Results.NotFound();
        if (!access.IsStaff && attachment.UploadedByUserId != access.UserId) return Results.Forbid();
        MarkDeleted(attachment, access.UserId, reason);
        access.Complaint!.UpdatedAt = attachment.DeletedAt;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = access.UserId,
            EventType = "ComplaintAttachmentDeleted", OccurredAt = attachment.DeletedAt!.Value
        });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ListPublicAsync(
        string reference, HttpContext context, ComplaintDbContext db, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, context, db, ct);
        if (access.Error is not null) return access.Error;
        var rows = await db.ComplaintAttachments.AsNoTracking()
            .Where(a => a.ComplaintId == access.Complaint!.Id && a.OrganizationId == access.Complaint.OrganizationId &&
                a.Visibility == "Public" && a.DeletedAt == null && a.PurgedAt == null)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.Sha256Hash, a.CreatedAt })
            .ToListAsync(ct);
        await PublicComplaintAccess.AuditAnonymousReadAsync(
            db, access.Complaint!.OrganizationId, access.Complaint.Id, access.Complaint.IsAnonymous, ct);
        return Results.Ok(rows);
    }

    private static async Task<IResult> UploadPublicAsync(
        string reference, HttpRequest request, HttpContext context,
        ComplaintDbContext db, IAttachmentStorage storage, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, context, db, ct);
        if (access.Error is not null) return access.Error;
        var formResult = await ReadSingleFileAsync(request, ct);
        if (formResult.Error is not null) return formResult.Error;
        var file = formResult.File!;
        StoredAttachment stored;
        try
        {
            await using var stream = file.OpenReadStream();
            stored = await storage.SaveAsync(stream, file.FileName, ct);
        }
        catch (AttachmentValidationException ex)
        {
            return Results.BadRequest(new { message = ex.Message });
        }
        catch (IOException)
        {
            return Results.Problem(title: "Attachment storage is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(title: "Attachment storage is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        // Guest credentials may be revoked while the request body is being received.
        var handedOffToPersistence = false;
        try
        {
            access = await GetPublicAccessAsync(reference, context, db, ct);
            if (access.Error is not null)
            {
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                return access.Error;
            }

            handedOffToPersistence = true;
            return await PersistAttachmentAsync(access.Complaint!, access.UserId, stored, "Public",
                $"/api/public/complaints/{reference}/attachments", string.Empty, context, db, storage, ct);
        }
        catch
        {
            if (!handedOffToPersistence)
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
    }

    private static async Task<IResult> DownloadPublicAsync(
        string reference, long attachmentId, HttpContext context,
        ComplaintDbContext db, IAttachmentStorage storage, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, context, db, ct);
        if (access.Error is not null) return access.Error;
        var attachment = await db.ComplaintAttachments.AsNoTracking().FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.ComplaintId == access.Complaint!.Id &&
            a.OrganizationId == access.Complaint.OrganizationId && a.Visibility == "Public" &&
            a.DeletedAt == null && a.PurgedAt == null, ct);
        if (attachment is null) return Results.NotFound();
        await PublicComplaintAccess.AuditAnonymousReadAsync(
            db, access.Complaint!.OrganizationId, access.Complaint.Id, access.Complaint.IsAnonymous, ct);
        return await DownloadAsync(attachment, storage, context, ct);
    }

    private static async Task<IResult> DeletePublicAsync(
        string reference, long attachmentId, HttpContext context,
        ComplaintDbContext db, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, context, db, ct);
        if (access.Error is not null) return access.Error;
        var attachment = await db.ComplaintAttachments.FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.ComplaintId == access.Complaint!.Id &&
            a.OrganizationId == access.Complaint.OrganizationId && a.Visibility == "Public" && a.DeletedAt == null, ct);
        if (attachment is null) return Results.NotFound();
        if (attachment.UploadedByUserId != access.UserId) return Results.Forbid();
        MarkDeleted(attachment, access.UserId, "Deleted by uploader.");
        access.Complaint!.UpdatedAt = attachment.DeletedAt;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = access.Complaint.OrganizationId, ActorUserId = access.UserId,
            EventType = "ComplaintAttachmentDeleted", OccurredAt = attachment.DeletedAt!.Value
        });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> PersistAttachmentAsync(
        Complaint complaint, int? userId, StoredAttachment stored, string visibility, string resourceLocation,
        string locationSuffix, HttpContext? publicContext, ComplaintDbContext db, IAttachmentStorage storage, CancellationToken ct)
    {
        var commitAttempted = false;
        try
        {
            // Serialize quota checks for a complaint so parallel uploads cannot exceed the configured limits.
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var lockedComplaint = await db.Complaints.FromSqlInterpolated(
                $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaint.Id} AND [OrganizationId] = {complaint.OrganizationId}")
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (lockedComplaint is null || lockedComplaint.AnonymousContentPurgedAt != null ||
                (publicContext is not null && !await PublicComplaintAccess
                    .VisibleComplaints(complaint.PublicReference!, publicContext, db).AnyAsync(c => c.Id == complaint.Id, ct)))
            {
                await transaction.RollbackAsync(ct);
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                return Results.NotFound();
            }

            var retained = db.ComplaintAttachments.Where(a => a.ComplaintId == complaint.Id &&
                a.OrganizationId == complaint.OrganizationId && a.StorageKey != null && a.PurgedAt == null);
            var retainedCount = await retained.CountAsync(ct);
            var retainedBytes = await retained.SumAsync(a => (long?)a.SizeBytes, ct) ?? 0;
            if (retainedCount >= AttachmentFilePolicy.MaximumRetainedAttachmentsPerComplaint ||
                retainedBytes + stored.SizeBytes > AttachmentFilePolicy.MaximumRetainedBytesPerComplaint)
            {
                await transaction.RollbackAsync(ct);
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                return Results.Conflict(new { message = "This complaint has reached its attachment quota. Delete older files and wait for their retention period to expire before uploading more." });
            }

            // On anonymous complaints a complainant's file name can identify them, so it is replaced and never stored.
            var fileName = stored.OriginalFileName;
            if (complaint.IsAnonymous && publicContext is not null)
            {
                var sequence = await db.ComplaintAttachments.CountAsync(a =>
                    a.ComplaintId == complaint.Id && a.OrganizationId == complaint.OrganizationId, ct) + 1;
                fileName = AttachmentFilePolicy.AnonymousFileName(sequence, stored.OriginalFileName);
            }

            var now = DateTime.UtcNow;
            var attachment = new ComplaintAttachment
            {
                OrganizationId = complaint.OrganizationId, ComplaintId = complaint.Id, UploadedByUserId = userId,
                StorageKey = stored.StorageKey, OriginalFileName = fileName, ContentType = stored.ContentType,
                SizeBytes = stored.SizeBytes, Sha256Hash = stored.Sha256Hash, Visibility = visibility, CreatedAt = now
            };
            db.ComplaintAttachments.Add(attachment);
            complaint.UpdatedAt = now;
            db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
            {
                OrganizationId = complaint.OrganizationId, ActorUserId = userId, TargetComplaintId = complaint.Id,
                EventType = "ComplaintAttachmentUploaded", OccurredAt = now
            });
            await db.SaveChangesAsync(ct);
            commitAttempted = true;
            await transaction.CommitAsync(ct);
            return Results.Created($"{resourceLocation}/{attachment.Id}{locationSuffix}", ToResponse(attachment));
        }
        catch
        {
            // A failed commit response does not prove that SQL Server rolled back.
            if (!commitAttempted)
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
    }

    private static async Task<IResult> DownloadAsync(
        ComplaintAttachment attachment, IAttachmentStorage storage, HttpContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attachment.StorageKey))
            return Results.StatusCode(StatusCodes.Status410Gone);
        Stream? stream;
        try { stream = await storage.OpenReadAsync(attachment.StorageKey, ct); }
        catch (IOException)
        {
            return Results.Problem(title: "Attachment storage is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(title: "Attachment storage is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        if (stream is null) return Results.StatusCode(StatusCodes.Status410Gone);
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Cache-Control"] = "private, no-store";
        return Results.File(stream, attachment.ContentType, attachment.OriginalFileName, enableRangeProcessing: false);
    }

    private static async Task<(IFormFile? File, IResult? Error)> ReadSingleFileAsync(HttpRequest request, CancellationToken ct)
    {
        if (!request.HasFormContentType)
            return (null, Results.BadRequest(new { message = "Upload must use multipart/form-data with one file field named 'file'." }));
        var sizeFeature = request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false }) sizeFeature.MaxRequestBodySize = MaximumRequestBytes;
        var form = await request.ReadFormAsync(ct);
        if (form.Files.Count != 1 || !string.Equals(form.Files[0].Name, "file", StringComparison.Ordinal))
            return (null, Results.BadRequest(new { message = "Exactly one multipart file field named 'file' is required." }));
        if (form.Files[0].Length <= 0 || form.Files[0].Length > AttachmentFilePolicy.MaximumFileSizeBytes)
            return (null, Results.BadRequest(new { message = "The file must be between 1 byte and 10 MB." }));
        return (form.Files[0], null);
    }

    private static async Task<(Complaint? Complaint, int? UserId, IResult? Error)> GetPublicAccessAsync(
        string reference, HttpContext context, ComplaintDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "private, no-store";
        var complaint = await PublicComplaintAccess.VisibleComplaints(reference, context, db).SingleOrDefaultAsync(ct);
        return complaint is null ? (null, null, Results.NotFound()) : (complaint, complaint.SubmittedByUserId, null);
    }

    private static async Task<StaffAccess> GetStaffAccessAsync(
        int organizationId, int complaintId, ClaimsPrincipal principal, ComplaintDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId)) return new StaffAccess(null, false, false, null, Results.Unauthorized());
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null) return new StaffAccess(null, false, false, null, Results.Forbid());
        var complaint = await db.Complaints.FirstOrDefaultAsync(c => c.Id == complaintId && c.OrganizationId == organizationId, ct);
        if (complaint is null) return new StaffAccess(null, false, false, null, Results.NotFound());
        await db.Entry(complaint).ReloadAsync(ct);

        OrganizationRole.TryNormalize(membership.Role, out var role);
        var isAdmin = role is OrganizationRole.Owner or OrganizationRole.Administrator;
        var isAssignedHandler = role == OrganizationRole.ComplaintHandler && complaint.AssignedToUserId == userId;
        var isComplainant = role == OrganizationRole.Complainant && complaint.SubmittedByUserId == userId;
        if (!isAdmin && !isAssignedHandler && !isComplainant)
            return new StaffAccess(null, false, false, null, Results.Forbid());
        return new StaffAccess(complaint, isAdmin || isAssignedHandler, isComplainant, userId, null);
    }

    private static object ToResponse(ComplaintAttachment a) => new
    {
        a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.Sha256Hash, a.Visibility, a.CreatedAt
    };

    private static void MarkDeleted(ComplaintAttachment attachment, int? actorUserId, string? reason)
    {
        attachment.DeletedAt = DateTime.UtcNow;
        attachment.DeletedByUserId = actorUserId;
        attachment.DeletionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out int userId) =>
        int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId);

    private sealed record StaffAccess(Complaint? Complaint, bool IsStaff, bool IsComplainant, int? UserId, IResult? Error);
}
