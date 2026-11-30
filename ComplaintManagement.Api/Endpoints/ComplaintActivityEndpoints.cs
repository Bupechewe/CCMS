using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text.Json;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class ComplaintActivityEndpoints
{
    private sealed record ActivityItem(
        string EventType,
        string Source,
        long SourceId,
        DateTime OccurredAt,
        int? ActorUserId,
        string? Detail,
        string? Previous = null,
        string? Current = null,
        string? ResolutionSummary = null,
        string? Visibility = null)
    {
        public string? ActorName { get; init; }
    }

    private sealed record ActivityCursor(
        int Version, int OrganizationId, int ComplaintId,
        long Ticks, string Source, long SourceId);

    private static readonly string[] Sources =
    [
        "Assignment", "Lifecycle", "Priority", "Communication", "Complaint",
        "AttachmentUpload", "AttachmentDeletion", "Classification", "Sla"
    ];

    private static string EncodeCursor(ActivityCursor cursor)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(cursor);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    public static void MapComplaintActivityEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/organizations/{organizationId:int}/complaints/{complaintId:int}/activity",
            GetActivityAsync)
            .RequireAuthorization()
            .WithTags("Complaint Activity");
    }

    private static async Task<IResult> GetActivityAsync(
        int organizationId,
        int complaintId,
        int? limit,
        string? cursor,
        ClaimsPrincipal principal,
        HttpContext http,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
                out var userId))
            return Results.Unauthorized();

        var requestedLimit = limit ?? 50;
        if (requestedLimit is < 1 or > 100)
            return Results.BadRequest(new
            {
                message = "Limit must be between 1 and 100."
            });

        ActivityCursor? pageCursor = null;

        if (cursor is not null)
        {
            if (cursor.Length is < 1 or > 512)
                return Results.BadRequest(new { message = "Invalid activity cursor." });

            try
            {
                var base64 = cursor.Replace('-', '+').Replace('_', '/');
                var padding = (4 - base64.Length % 4) % 4;
                var bytes = Convert.FromBase64String(
                    base64 + new string('=', padding));

                pageCursor = JsonSerializer.Deserialize<ActivityCursor>(bytes);

                if (pageCursor is null ||
                    pageCursor.Version != 1 ||
                    pageCursor.OrganizationId != organizationId ||
                    pageCursor.ComplaintId != complaintId ||
                    pageCursor.SourceId <= 0 ||
                    pageCursor.Ticks < DateTime.MinValue.Ticks ||
                    pageCursor.Ticks > DateTime.MaxValue.Ticks ||
                    !Sources.Contains(pageCursor.Source, StringComparer.Ordinal))
                {
                    return Results.BadRequest(new { message = "Invalid activity cursor." });
                }
            }
            catch (Exception ex) when (
                ex is FormatException or JsonException or ArgumentException)
            {
                return Results.BadRequest(new { message = "Invalid activity cursor." });
            }
        }

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => new { m.Role })
            .SingleOrDefaultAsync(ct);

        if (membership is null ||
            !OrganizationRole.TryNormalize(membership.Role, out var role))
            return Results.Forbid();

        var canViewAll =
            role is OrganizationRole.Owner or OrganizationRole.Administrator;

        var canViewAssigned =
            role == OrganizationRole.ComplaintHandler;

        if (!canViewAll && !canViewAssigned)
            return Results.Forbid();

        var complaint = await db.Complaints
            .AsNoTracking()
            .Where(c =>
                c.Id == complaintId &&
                c.OrganizationId == organizationId &&
                (canViewAll || c.AssignedToUserId == userId))
            .Select(c => new
            {
                c.Id,
                c.SubmittedAt,
                c.SubmittedByUserId
            })
            .SingleOrDefaultAsync(ct);

        if (complaint is null)
            return Results.NotFound();

        http.Response.Headers.CacheControl = "private, no-store";

        // Fetch only the newest bounded subset from each source.
        // Taking limit + 1 allows us to detect additional events.
        var take = requestedLimit + 1;
        var events = new List<ActivityItem>();

        var hasCursor = pageCursor is not null;
        var cursorTime = hasCursor
            ? new DateTime(pageCursor!.Ticks, DateTimeKind.Utc)
            : DateTime.MinValue;
        var cursorId = pageCursor?.SourceId ?? 0;

        bool SourceAfter(string source) =>
            hasCursor &&
            string.CompareOrdinal(source, pageCursor!.Source) > 0;

        bool SameSource(string source) =>
            hasCursor &&
            string.Equals(source, pageCursor!.Source, StringComparison.Ordinal);

        // The original submission is an immutable timeline event.
        // Apply the same cursor ordering as the other event sources.
        if (!hasCursor ||
            complaint.SubmittedAt < cursorTime ||
            (complaint.SubmittedAt == cursorTime &&
             (SourceAfter("Complaint") ||
              (SameSource("Complaint") && complaint.Id < cursorId))))
        {
            events.Add(new ActivityItem(
                "ComplaintSubmitted",
                "Complaint",
                complaint.Id,
                complaint.SubmittedAt,
                complaint.SubmittedByUserId,
                null));
        }

        var classificationAfter = SourceAfter("Classification");
        var classificationSame = SameSource("Classification");

        var assignmentAfter = SourceAfter("Assignment");
        var assignmentSame = SameSource("Assignment");
        var lifecycleAfter = SourceAfter("Lifecycle");
        var lifecycleSame = SameSource("Lifecycle");
        var priorityAfter = SourceAfter("Priority");
        var prioritySame = SameSource("Priority");
        var communicationAfter = SourceAfter("Communication");
        var communicationSame = SameSource("Communication");
        var uploadAfter = SourceAfter("AttachmentUpload");
        var uploadSame = SameSource("AttachmentUpload");
        var deletionAfter = SourceAfter("AttachmentDeletion");
        var deletionSame = SameSource("AttachmentDeletion");

        events.AddRange(await db.ComplaintClassificationHistory
            .AsNoTracking()
            .Where(h => h.OrganizationId == organizationId &&
                        h.ComplaintId == complaintId)
            .Where(h => !hasCursor ||
                h.OccurredAt < cursorTime ||
                (h.OccurredAt == cursorTime &&
                 (classificationAfter ||
                  (classificationSame && h.Id < cursorId))))
            .OrderByDescending(h => h.OccurredAt)
            .ThenByDescending(h => h.Id)
            .Take(take)
            .Select(h => new ActivityItem(
                "ClassificationChanged",
                "Classification",
                h.Id,
                h.OccurredAt,
                h.ChangedByUserId, null, null, null, null, null))
            .ToListAsync(ct));

        events.AddRange(await db.ComplaintAssignmentHistory
            .AsNoTracking()
            .Where(h => h.OrganizationId == organizationId &&
                        h.ComplaintId == complaintId)
            .Where(h => !hasCursor ||
                h.OccurredAt < cursorTime ||
                (h.OccurredAt == cursorTime &&
                 (assignmentAfter || (assignmentSame && h.Id < cursorId))))
            .OrderByDescending(h => h.OccurredAt)
            .ThenByDescending(h => h.Id)
            .Take(take)
            .Select(h => new ActivityItem(
                "AssignmentChanged", "Assignment", h.Id,
                h.OccurredAt, h.AssignedByUserId, h.Reason,
                db.Users.Where(u => u.Id == h.PreviousAssigneeUserId).Select(u => u.FullName).FirstOrDefault(),
                db.Users.Where(u => u.Id == h.AssignedToUserId).Select(u => u.FullName).FirstOrDefault(),
                null, null))
            .ToListAsync(ct));

        events.AddRange(await db.ComplaintLifecycleHistory
            .AsNoTracking()
            .Where(h => h.OrganizationId == organizationId &&
                        h.ComplaintId == complaintId)
            .Where(h => !hasCursor ||
                h.OccurredAt < cursorTime ||
                (h.OccurredAt == cursorTime &&
                 (lifecycleAfter || (lifecycleSame && h.Id < cursorId))))
            .OrderByDescending(h => h.OccurredAt)
            .ThenByDescending(h => h.Id)
            .Take(take)
            .Select(h => new ActivityItem(
                h.EventType, "Lifecycle", h.Id,
                h.OccurredAt, h.ActorUserId, h.Reason,
                db.WorkflowStates.Where(s => s.Id == h.FromWorkflowStateId).Select(s => s.Name).FirstOrDefault(),
                db.WorkflowStates.Where(s => s.Id == h.ToWorkflowStateId).Select(s => s.Name).FirstOrDefault(),
                h.ResolutionSummary, null))
            .ToListAsync(ct));

        events.AddRange(await db.ComplaintPriorityHistory
            .AsNoTracking()
            .Where(h => h.OrganizationId == organizationId &&
                        h.ComplaintId == complaintId)
            .Where(h => !hasCursor ||
                h.OccurredAt < cursorTime ||
                (h.OccurredAt == cursorTime &&
                 (priorityAfter || (prioritySame && h.Id < cursorId))))
            .OrderByDescending(h => h.OccurredAt)
            .ThenByDescending(h => h.Id)
            .Take(take)
            .Select(h => new ActivityItem(
                "PriorityChanged", "Priority", h.Id,
                h.OccurredAt, h.ChangedByUserId,
                h.NewPriority, h.PreviousPriority, h.NewPriority, null, null))
            .ToListAsync(ct));

        events.AddRange(await db.ComplaintMessages
            .AsNoTracking()
            .Where(m => m.OrganizationId == organizationId &&
                        m.ComplaintId == complaintId)
            .Where(m => !hasCursor ||
                m.CreatedAt < cursorTime ||
                (m.CreatedAt == cursorTime &&
                 (communicationAfter || (communicationSame && m.Id < cursorId))))
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(take)
            .Select(m => new ActivityItem(
                m.MessageType, "Communication", m.Id,
                m.CreatedAt, m.AuthorUserId, null, null, null, null,
                m.MessageType == "InternalNote" ? "Internal" : "Public"))
            .ToListAsync(ct));

        events.AddRange(await db.ComplaintAttachments
            .AsNoTracking()
            .Where(a => a.OrganizationId == organizationId &&
                        a.ComplaintId == complaintId)
            .Where(a => !hasCursor ||
                a.CreatedAt < cursorTime ||
                (a.CreatedAt == cursorTime &&
                 (uploadAfter || (uploadSame && a.Id < cursorId))))
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(take)
            .Select(a => new ActivityItem(
                "AttachmentUploaded", "AttachmentUpload", a.Id,
                a.CreatedAt, a.UploadedByUserId,
                a.OriginalFileName, null, null, null, a.Visibility))
            .ToListAsync(ct));

        events.AddRange(await db.ComplaintAttachments
            .AsNoTracking()
            .Where(a => a.OrganizationId == organizationId &&
                        a.ComplaintId == complaintId &&
                        a.DeletedAt != null)
            .Where(a => !hasCursor ||
                a.DeletedAt!.Value < cursorTime ||
                (a.DeletedAt!.Value == cursorTime &&
                 (deletionAfter || (deletionSame && a.Id < cursorId))))
            .OrderByDescending(a => a.DeletedAt)
            .ThenByDescending(a => a.Id)
            .Take(take)
            .Select(a => new ActivityItem(
                "AttachmentDeleted", "AttachmentDeletion", a.Id,
                a.DeletedAt!.Value, a.DeletedByUserId,
                a.OriginalFileName, null, null, null, a.Visibility))
            .ToListAsync(ct));

        var slaAfter = SourceAfter("Sla");
        var slaSame = SameSource("Sla");
        events.AddRange(await db.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e => e.OrganizationId == organizationId && e.ComplaintId == complaintId)
            .Where(e => !hasCursor || e.EscalatedAt < cursorTime ||
                (e.EscalatedAt == cursorTime && (slaAfter || (slaSame && e.Id < cursorId))))
            .OrderByDescending(e => e.EscalatedAt).ThenByDescending(e => e.Id)
            .Take(take)
            .Select(e => new ActivityItem("SlaEscalated", "Sla", e.Id, e.EscalatedAt, null,
                e.DeadlineType, null, null, null, "Internal"))
            .ToListAsync(ct));

        var ordered = events
            .OrderByDescending(e => e.OccurredAt)
            .ThenBy(e => e.Source, StringComparer.Ordinal)
            .ThenByDescending(e => e.SourceId)
            .Take(take)
            .ToList();

        var hasMore = ordered.Count > requestedLimit;
        var pageItems = ordered.Take(requestedLimit).ToList();
        var last = pageItems.LastOrDefault();

        var nextCursor = hasMore && last is not null
            ? EncodeCursor(new ActivityCursor(
                1, organizationId, complaintId,
                last.OccurredAt.Ticks, last.Source, last.SourceId))
            : null;

        var actorIds = pageItems.Where(item => item.ActorUserId.HasValue)
            .Select(item => item.ActorUserId!.Value).Distinct().ToArray();
        var actorNames = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return Results.Ok(new
        {
            complaintId,
            limit = requestedLimit,
            hasMore,
            nextCursor,
            items = pageItems.Select(item => item.ActorUserId is int actorId && actorNames.TryGetValue(actorId, out var name)
                ? item with { ActorName = name }
                : item)
        });
    }
}
