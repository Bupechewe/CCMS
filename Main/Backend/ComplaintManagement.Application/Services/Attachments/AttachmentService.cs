using ComplaintManagement.Application.Services.Idempotency;
using ComplaintManagement.Application.Mappings;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Attachments;

public sealed record StaffAccess(Complaint? Complaint, bool IsStaff, bool IsComplainant, int? UserId, ServiceResult? Error);

public interface IAttachmentService
{
    Task<ServiceResult> ListStaffAsync(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
    Task<ServiceResult> UploadStaffAsync(RequestContext ctx, int organizationId, int complaintId, string? requestedVisibility, Func<CancellationToken, Task<(UploadedFile? File, ServiceResult? Error)>> readFile, CancellationToken ct);
    Task<ServiceResult> DownloadStaffAsync(RequestContext ctx, int organizationId, int complaintId, long attachmentId, CancellationToken ct);
    Task<ServiceResult> DeleteStaffAsync(RequestContext ctx, int organizationId, int complaintId, long attachmentId, string? reason, CancellationToken ct);
    Task<ServiceResult> ListPublicAsync(RequestContext ctx, string reference, CancellationToken ct);
    Task<ServiceResult> UploadPublicAsync(RequestContext ctx, string reference, Func<CancellationToken, Task<(UploadedFile? File, ServiceResult? Error)>> readFile, CancellationToken ct);
    Task<ServiceResult> DownloadPublicAsync(RequestContext ctx, string reference, long attachmentId, CancellationToken ct);
    Task<ServiceResult> DeletePublicAsync(RequestContext ctx, string reference, long attachmentId, CancellationToken ct);
}

public sealed class AttachmentService(
    IApplicationDbContext db, IAttachmentStorage storage, IIdempotencyService idempotency) : IAttachmentService
{
    public async Task<ServiceResult> ListStaffAsync(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, ctx.User, db, ct);
        if (access.Error is not null) return access.Error;
        var query = db.ComplaintAttachments.AsNoTracking()
            .Where(a => a.OrganizationId == organizationId && a.ComplaintId == complaintId && a.DeletedAt == null && a.PurgedAt == null);
        if (!access.IsStaff) query = query.Where(a => a.Visibility == "Public");
        var rows = await query.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.Sha256Hash, a.Visibility,
                a.CreatedAt, a.UploadedByUserId, UploadedBy = a.UploadedByUserId == null ? null : db.Users.Where(u => u.Id == a.UploadedByUserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        return ServiceResults.Ok(rows);
    }

    public async Task<ServiceResult> UploadStaffAsync(RequestContext ctx, int organizationId, int complaintId, string? requestedVisibility, Func<CancellationToken, Task<(UploadedFile? File, ServiceResult? Error)>> readFile, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, ctx.User, db, ct);
        if (access.Error is not null) return access.Error;
        if (!access.IsStaff && !access.IsComplainant) return ServiceResults.Forbid();

        var visibility = requestedVisibility ?? string.Empty;
        if (string.IsNullOrWhiteSpace(visibility)) visibility = "Public";
        if (visibility is not ("Public" or "Internal"))
            return ServiceResults.BadRequest(new { message = "Visibility must be Public or Internal." });
        if (visibility == "Internal" && !access.IsStaff)
            return ServiceResults.Forbid();

        var formResult = await readFile(ct);
        if (formResult.Error is not null) return formResult.Error;
        var file = formResult.File!;
        var content = await HashContentAsync(ctx, file, ct);
        return await idempotency.RunAsync(ctx, $"user:{access.UserId}",
            new { operation = "attachment", organizationId, complaintId, visibility, file.FileName, content }, async attempt =>
        {
            StoredAttachment stored;
            try
            {
                await using var stream = file.OpenReadStream();
                stored = await storage.SaveAsync(stream, file.FileName, ct);
            }
            catch (AttachmentValidationException ex)
            {
                return ServiceResults.BadRequest(new { message = ex.Message });
            }
            catch (IOException)
            {
                return ServiceResults.Problem(title: "Attachment storage is unavailable.", statusCode: 503);
            }
            catch (UnauthorizedAccessException)
            {
                return ServiceResults.Problem(title: "Attachment storage is unavailable.", statusCode: 503);
            }

            // Re-check membership, account state and current assignment after the upload has been buffered.
            var handedOffToPersistence = false;
            try
            {
                access = await GetStaffAccessAsync(organizationId, complaintId, ctx.User, db, ct);
                if (access.Error is not null || (!access.IsStaff && !access.IsComplainant) || (visibility == "Internal" && !access.IsStaff))
                {
                    await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                    return access.Error ?? ServiceResults.Forbid();
                }

                handedOffToPersistence = true;
                return await PersistAttachmentAsync(access.Complaint!, access.UserId, stored, visibility,
                    $"/api/organizations/{organizationId}/complaints/{complaintId}/attachments", "/download", null, attempt, db, storage, ct);
            }
            catch
            {
                if (!handedOffToPersistence)
                    await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                throw;
            }
        }, ct);
    }

    public async Task<ServiceResult> DownloadStaffAsync(RequestContext ctx, int organizationId, int complaintId, long attachmentId, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, ctx.User, db, ct);
        if (access.Error is not null) return access.Error;
        var attachment = await db.ComplaintAttachments.AsNoTracking().FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.OrganizationId == organizationId && a.ComplaintId == complaintId &&
            a.DeletedAt == null && a.PurgedAt == null, ct);
        if (attachment is null) return ServiceResults.NotFound();
        if (attachment.Visibility == "Internal" && !access.IsStaff) return ServiceResults.NotFound();
        return await DownloadAsync(attachment, storage, ctx, ct);
    }

    public async Task<ServiceResult> DeleteStaffAsync(RequestContext ctx, int organizationId, int complaintId, long attachmentId, string? reason, CancellationToken ct)
    {
        var access = await GetStaffAccessAsync(organizationId, complaintId, ctx.User, db, ct);
        if (access.Error is not null) return access.Error;
        if (reason?.Length > 500) return ServiceResults.BadRequest(new { message = "Deletion reason cannot exceed 500 characters." });
        var attachment = await db.ComplaintAttachments.FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.OrganizationId == organizationId && a.ComplaintId == complaintId && a.DeletedAt == null, ct);
        if (attachment is null) return ServiceResults.NotFound();
        if (!access.IsStaff && attachment.UploadedByUserId != access.UserId) return ServiceResults.Forbid();
        MarkDeleted(attachment, access.UserId, reason);
        access.Complaint!.UpdatedAt = attachment.DeletedAt;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId, ActorUserId = access.UserId,
            EventType = "ComplaintAttachmentDeleted", OccurredAt = attachment.DeletedAt!.Value
        });
        await db.SaveChangesAsync(ct);
        return ServiceResults.NoContent();
    }

    public async Task<ServiceResult> ListPublicAsync(RequestContext ctx, string reference, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, ctx, db, ct);
        if (access.Error is not null) return access.Error;
        var rows = await db.ComplaintAttachments.AsNoTracking()
            .Where(a => a.ComplaintId == access.Complaint!.Id && a.OrganizationId == access.Complaint.OrganizationId &&
                a.Visibility == "Public" && a.DeletedAt == null && a.PurgedAt == null)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new { a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.Sha256Hash, a.CreatedAt })
            .ToListAsync(ct);
        await PublicComplaintAccess.AuditAnonymousReadAsync(
            db, access.Complaint!.OrganizationId, access.Complaint.Id, access.Complaint.IsAnonymous, ct);
        return ServiceResults.Ok(rows);
    }

    public async Task<ServiceResult> UploadPublicAsync(RequestContext ctx, string reference, Func<CancellationToken, Task<(UploadedFile? File, ServiceResult? Error)>> readFile, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, ctx, db, ct);
        if (access.Error is not null) return access.Error;
        if (await OrganizationSuspension.IsSuspendedAsync(db, access.Complaint!.OrganizationId, ct))
            return OrganizationSuspension.ReadOnlyRefusal();
        var formResult = await readFile(ct);
        if (formResult.Error is not null) return formResult.Error;
        var file = formResult.File!;
        var content = await HashContentAsync(ctx, file, ct);
        return await idempotency.RunAsync(ctx, PublicComplaintAccess.RetryScope(ctx),
            new { operation = "public-attachment", reference, file.FileName, content }, async attempt =>
        {
            StoredAttachment stored;
            try
            {
                await using var stream = file.OpenReadStream();
                stored = await storage.SaveAsync(stream, file.FileName, ct);
            }
            catch (AttachmentValidationException ex)
            {
                return ServiceResults.BadRequest(new { message = ex.Message });
            }
            catch (IOException)
            {
                return ServiceResults.Problem(title: "Attachment storage is unavailable.", statusCode: 503);
            }
            catch (UnauthorizedAccessException)
            {
                return ServiceResults.Problem(title: "Attachment storage is unavailable.", statusCode: 503);
            }

            // Guest credentials may be revoked while the Request body is being received.
            var handedOffToPersistence = false;
            try
            {
                access = await GetPublicAccessAsync(reference, ctx, db, ct);
                if (access.Error is not null)
                {
                    await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                    return access.Error;
                }

                handedOffToPersistence = true;
                return await PersistAttachmentAsync(access.Complaint!, access.UserId, stored, "Public",
                    $"/api/public/complaints/{reference}/attachments", string.Empty, ctx, attempt, db, storage, ct);
            }
            catch
            {
                if (!handedOffToPersistence)
                    await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                throw;
            }
        }, ct);
    }

    public async Task<ServiceResult> DownloadPublicAsync(RequestContext ctx, string reference, long attachmentId, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, ctx, db, ct);
        if (access.Error is not null) return access.Error;
        var attachment = await db.ComplaintAttachments.AsNoTracking().FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.ComplaintId == access.Complaint!.Id &&
            a.OrganizationId == access.Complaint.OrganizationId && a.Visibility == "Public" &&
            a.DeletedAt == null && a.PurgedAt == null, ct);
        if (attachment is null) return ServiceResults.NotFound();
        await PublicComplaintAccess.AuditAnonymousReadAsync(
            db, access.Complaint!.OrganizationId, access.Complaint.Id, access.Complaint.IsAnonymous, ct);
        return await DownloadAsync(attachment, storage, ctx, ct);
    }

    public async Task<ServiceResult> DeletePublicAsync(RequestContext ctx, string reference, long attachmentId, CancellationToken ct)
    {
        var access = await GetPublicAccessAsync(reference, ctx, db, ct);
        if (access.Error is not null) return access.Error;
        if (await OrganizationSuspension.IsSuspendedAsync(db, access.Complaint!.OrganizationId, ct))
            return OrganizationSuspension.ReadOnlyRefusal();
        var attachment = await db.ComplaintAttachments.FirstOrDefaultAsync(a =>
            a.Id == attachmentId && a.ComplaintId == access.Complaint!.Id &&
            a.OrganizationId == access.Complaint.OrganizationId && a.Visibility == "Public" && a.DeletedAt == null, ct);
        if (attachment is null) return ServiceResults.NotFound();
        if (attachment.UploadedByUserId != access.UserId) return ServiceResults.Forbid();
        MarkDeleted(attachment, access.UserId, "Deleted by uploader.");
        access.Complaint!.UpdatedAt = attachment.DeletedAt;
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = access.Complaint.OrganizationId, ActorUserId = access.UserId,
            EventType = "ComplaintAttachmentDeleted", OccurredAt = attachment.DeletedAt!.Value
        });
        await db.SaveChangesAsync(ct);
        return ServiceResults.NoContent();
    }

    /// <summary>Identifies the uploaded bytes for retry safety. Skipped when no key was sent.</summary>
    private static async Task<string> HashContentAsync(RequestContext ctx, UploadedFile file, CancellationToken ct)
    {
        if (ctx.IdempotencyKey is null) return string.Empty;
        await using var stream = file.OpenReadStream();
        return Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct));
    }

    private static async Task<ServiceResult> PersistAttachmentAsync(
        Complaint complaint, int? userId, StoredAttachment stored, string visibility, string resourceLocation,
        string locationSuffix, RequestContext? publicContext, IdempotentAttempt attempt, IApplicationDbContext db, IAttachmentStorage storage, CancellationToken ct)
    {
        var commitAttempted = false;
        try
        {
            // Serialize quota checks for a complaint so parallel uploads cannot exceed the configured limits.
            await using var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
            var lockedComplaint = await db.Complaints.FromSql(
                $"SELECT * FROM [Complaints] WITH (UPDLOCK, HOLDLOCK) WHERE [Id] = {complaint.Id} AND [OrganizationId] = {complaint.OrganizationId}")
                .AsNoTracking().SingleOrDefaultAsync(ct);
            if (lockedComplaint is null || lockedComplaint.AnonymousContentPurgedAt != null ||
                (publicContext is not null && !await PublicComplaintAccess
                    .VisibleComplaints(complaint.PublicReference!, publicContext, db).AnyAsync(c => c.Id == complaint.Id, ct)))
            {
                await transaction.RollbackAsync(ct);
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
                return ServiceResults.NotFound();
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
                return ServiceResults.Conflict(new { message = "This complaint has reached its attachment quota. Delete older files and wait for their retention period to expire before uploading more." });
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
            var location = $"{resourceLocation}/{attachment.Id}{locationSuffix}";
            var created = attachment.ToResponse();
            await attempt.SaveAsync(201, location, created, ct);
            commitAttempted = true;
            await transaction.CommitAsync(ct);
            return ServiceResults.Created(location, created);
        }
        catch
        {
            // A failed commit response does not prove that SQL Server rolled back.
            if (!commitAttempted)
                await storage.DeleteAsync(stored.StorageKey, CancellationToken.None);
            throw;
        }
    }

    private static async Task<ServiceResult> DownloadAsync(
        ComplaintAttachment attachment, IAttachmentStorage storage, RequestContext context, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attachment.StorageKey))
            return ServiceResults.StatusCode(410);
        Stream? stream;
        try { stream = await storage.OpenReadAsync(attachment.StorageKey, ct); }
        catch (IOException)
        {
            return ServiceResults.Problem(title: "Attachment storage is unavailable.", statusCode: 503);
        }
        catch (UnauthorizedAccessException)
        {
            return ServiceResults.Problem(title: "Attachment storage is unavailable.", statusCode: 503);
        }
        if (stream is null) return ServiceResults.StatusCode(410);
        context.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
        context.NoStore();
        return ServiceResults.File(stream, attachment.ContentType, attachment.OriginalFileName);
    }

    private static async Task<(Complaint? Complaint, int? UserId, ServiceResult? Error)> GetPublicAccessAsync(
        string reference, RequestContext context, IApplicationDbContext db, CancellationToken ct)
    {
        context.NoStore();
        var complaint = await PublicComplaintAccess.VisibleComplaints(reference, context, db).SingleOrDefaultAsync(ct);
        return complaint is null ? (null, null, ServiceResults.NotFound()) : (complaint, complaint.SubmittedByUserId, null);
    }

    private static async Task<StaffAccess> GetStaffAccessAsync(
        int organizationId, int complaintId, ClaimsPrincipal principal, IApplicationDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId)) return new StaffAccess(null, false, false, null, ServiceResults.Unauthorized());
        var membership = await db.OrganizationMemberships.AsNoTracking().FirstOrDefaultAsync(m =>
            m.OrganizationId == organizationId && m.UserId == userId && m.IsActive &&
            m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed, ct);
        if (membership is null) return new StaffAccess(null, false, false, null, ServiceResults.Forbid());
        var complaint = await db.Complaints.FirstOrDefaultAsync(c => c.Id == complaintId && c.OrganizationId == organizationId, ct);
        if (complaint is null) return new StaffAccess(null, false, false, null, ServiceResults.NotFound());
        await db.Entry(complaint).ReloadAsync(ct);

        OrganizationRole.TryNormalize(membership.Role, out var role);
        var isAdmin = role is OrganizationRole.Owner or OrganizationRole.Administrator;
        var isAssignedHandler = role == OrganizationRole.ComplaintHandler && complaint.AssignedToUserId == userId;
        var isComplainant = role == OrganizationRole.Complainant && complaint.SubmittedByUserId == userId;
        if (!isAdmin && !isAssignedHandler && !isComplainant)
            return new StaffAccess(null, false, false, null, ServiceResults.Forbid());
        return new StaffAccess(complaint, isAdmin || isAssignedHandler, isComplainant, userId, null);
    }

    private static void MarkDeleted(ComplaintAttachment attachment, int? actorUserId, string? reason)
    {
        attachment.DeletedAt = DateTime.UtcNow;
        attachment.DeletedByUserId = actorUserId;
        attachment.DeletionReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }
}
