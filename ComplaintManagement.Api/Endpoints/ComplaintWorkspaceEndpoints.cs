using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Models;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class ComplaintWorkspaceEndpoints
{
    private sealed class WorkItem
    {
        public int Id { get; init; }
        public string? PublicReference { get; init; }
        public required string Subject { get; init; }
        public required string Status { get; init; }
        public required string Priority { get; init; }
        public DateTime SubmittedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }
        public DateTime? AssignedAt { get; init; }
        public DateTime? NextDueAt { get; init; }
        public string? AssignedTo { get; init; }
        public bool IsAssigned { get; init; }
        public bool IsOpen { get; init; }
        public bool IsResolved { get; init; }
        public bool IsClosed { get; init; }
        public bool IsInProgress { get; init; }
        public bool IsWaitingForReply { get; init; }
    }

    public static void MapComplaintWorkspaceEndpoints(this IEndpointRouteBuilder app)
    {
        var organization = app.MapGroup("/api/organizations/{organizationId:int}")
            .RequireAuthorization().WithTags("Complaint Workspace");
        organization.MapGet("/work-queue", GetQueueAsync);
        organization.MapGet("/workspace", GetWorkspaceAsync);
        organization.MapGet("/workspace/activity", GetActivityAsync);

        app.MapGet("/api/me/complaints", GetMyComplaintsAsync)
            .RequireAuthorization().WithTags("Complaint Workspace");
    }

    private static Task<string?> GetRoleAsync(
        int organizationId, int userId, ComplaintDbContext db, CancellationToken ct) =>
        db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId &&
                m.IsActive && m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);

    private static IQueryable<Complaint>? GetVisibleComplaints(
        string? role, int organizationId, int userId, ComplaintDbContext db)
    {
        var complaints = db.Complaints.AsNoTracking().Where(c => c.OrganizationId == organizationId && c.SubmittedByUserId != userId);
        if (OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewOrganizationComplaints))
            return complaints;
        if (OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewAssignedComplaints))
            return complaints.Where(c => c.AssignedToUserId == userId);
        return null;
    }

    private static IQueryable<WorkItem> ToWorkItems(IQueryable<Complaint> complaints, ComplaintDbContext db) =>
        complaints.Select(c => new WorkItem
        {
            Id = c.Id,
            PublicReference = c.PublicReference,
            Subject = c.Subject,
            Status = c.Status,
            Priority = c.Priority,
            SubmittedAt = c.SubmittedAt,
            UpdatedAt = c.UpdatedAt,
            AssignedTo = c.AssignedToUser == null ? null : c.AssignedToUser.FullName,
            IsAssigned = c.AssignedToUserId != null,
            AssignedAt = db.ComplaintAssignmentHistory
                .Where(h => c.AssignedToUserId != null && h.AssignedToUserId == c.AssignedToUserId &&
                    h.OrganizationId == c.OrganizationId && h.ComplaintId == c.Id)
                .OrderByDescending(h => h.OccurredAt).Select(h => (DateTime?)h.OccurredAt).FirstOrDefault(),
            IsOpen = c.CurrentState == null
                ? c.ResolvedAt == null && c.ClosedAt == null
                : c.CurrentState.LifecycleStage == "Active",
            IsResolved = c.CurrentState == null
                ? c.ResolvedAt != null && c.ClosedAt == null
                : c.CurrentState.LifecycleStage == "Resolved",
            IsClosed = c.CurrentState == null
                ? c.ClosedAt != null
                : c.CurrentState.LifecycleStage == "Closed",
            IsInProgress = c.CurrentState != null && c.CurrentState.LifecycleStage == "Active" && !c.CurrentState.IsInitial,
            IsWaitingForReply = !db.ComplaintMessages.Any(m =>
                m.OrganizationId == c.OrganizationId && m.ComplaintId == c.Id && m.MessageType == "PublicReply"),
            NextDueAt = db.ComplaintSlas
                .Where(s => s.OrganizationId == c.OrganizationId && s.ComplaintId == c.Id &&
                    s.EndedAt == null && s.ResolvedAt == null)
                .OrderByDescending(s => s.CycleNumber)
                .Select(s => (DateTime?)(s.FirstResponseAt == null && s.ResponseDueAt < s.ResolutionDueAt
                    ? s.ResponseDueAt : s.ResolutionDueAt))
                .FirstOrDefault()
        });

    private static async Task<IResult> GetQueueAsync(
        int organizationId, [AsParameters] ComplaintCohortFilters filters, string? search, string? focus, string? sort,
        int? page, DateOnly? from, DateOnly? to, ClaimsPrincipal principal, HttpContext http, ComplaintDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();

        var index = page ?? 1;
        var bucket = focus ?? "all";
        var order = sort ?? "newest";
        if (index is < 1 or > 100_000 || search?.Length > 200 || !filters.IsValid ||
            bucket is not ("all" or "open" or "unassigned" or "overdue" or "urgent" or "awaiting-response" or "completed" or "resolved" or "closed" or "in-progress" or "new-assignments") ||
            order is not ("newest" or "oldest" or "due" or "priority") ||
            to == DateOnly.MaxValue || (from.HasValue && to.HasValue && from.Value > to.Value))
            return Results.BadRequest(new { message = "Invalid complaint queue filters." });

        var role = await GetRoleAsync(organizationId, userId, db, ct);
        var visible = GetVisibleComplaints(role, organizationId, userId, db);
        if (visible is null) return Results.Forbid();

        var visibleStatuses = visible.Select(c => c.Status).Distinct();
        if (search?.Trim() is { Length: > 0 } term)
            visible = visible.Where(c => c.Subject.Contains(term) || (c.PublicReference != null && c.PublicReference.Contains(term)));
        visible = filters.Apply(visible);
        if (from is DateOnly firstDay)
        {
            var start = firstDay.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            visible = visible.Where(c => c.SubmittedAt >= start);
        }
        if (to is DateOnly lastDay)
        {
            var end = lastDay.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            visible = visible.Where(c => c.SubmittedAt < end);
        }

        var now = DateTime.UtcNow;
        var lastWeek = now.AddDays(-7);
        var queue = ToWorkItems(visible, db);
        queue = bucket switch
        {
            "open" => queue.Where(c => c.IsOpen),
            "unassigned" => queue.Where(c => c.IsOpen && !c.IsAssigned),
            "overdue" => queue.Where(c => c.IsOpen && c.NextDueAt <= now),
            "urgent" => queue.Where(c => c.IsOpen && c.Priority == ComplaintPriority.Urgent),
            "awaiting-response" => queue.Where(c => c.IsOpen && c.IsWaitingForReply),
            "completed" => queue.Where(c => !c.IsOpen),
            "resolved" => queue.Where(c => c.IsResolved),
            "closed" => queue.Where(c => c.IsClosed),
            "in-progress" => queue.Where(c => c.IsInProgress),
            "new-assignments" => queue.Where(c => c.AssignedAt >= lastWeek),
            _ => queue
        };

        var ordered = order switch
        {
            "oldest" => queue.OrderBy(c => c.SubmittedAt).ThenBy(c => c.Id),
            "due" => queue.OrderBy(c => c.NextDueAt == null).ThenBy(c => c.NextDueAt).ThenBy(c => c.Id),
            "priority" => queue.OrderByDescending(c => c.Priority == ComplaintPriority.Urgent)
                .ThenByDescending(c => c.Priority == ComplaintPriority.High)
                .ThenByDescending(c => c.Priority == ComplaintPriority.Normal)
                .ThenByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id),
            _ when bucket == "new-assignments" => queue.OrderByDescending(c => c.AssignedAt).ThenByDescending(c => c.Id),
            _ => queue.OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
        };

        const int pageSize = 20;
        var items = await ordered.Skip((index - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        var statuses = await visibleStatuses.OrderBy(s => s).ToListAsync(ct);
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new { Items = items.Take(pageSize), Page = index, HasMore = items.Count > pageSize, Statuses = statuses, AsOf = now });
    }

    private static async Task<IResult> GetWorkspaceAsync(
        int organizationId, ClaimsPrincipal principal, HttpContext http, ComplaintDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
        var role = await GetRoleAsync(organizationId, userId, db, ct);
        var visible = GetVisibleComplaints(role, organizationId, userId, db);
        if (visible is null) return Results.Forbid();

        var queue = ToWorkItems(visible, db);
        var overview = await queue.GroupBy(c => 1).Select(g => new
        {
            Total = g.Count(),
            Open = g.Count(c => c.IsOpen),
            InProgress = g.Count(c => c.IsInProgress),
            Unassigned = g.Count(c => c.IsOpen && !c.IsAssigned),
            Urgent = g.Count(c => c.IsOpen && c.Priority == ComplaintPriority.Urgent),
            Completed = g.Count(c => !c.IsOpen),
            Resolved = g.Count(c => c.IsResolved),
            Closed = g.Count(c => c.IsClosed)
        }).SingleOrDefaultAsync(ct);
        var now = DateTime.UtcNow;
        var lastWeek = now.AddDays(-7);
        var open = queue.Where(c => c.IsOpen);
        var overdue = await open.CountAsync(c => c.NextDueAt <= now, ct);
        var awaitingReply = await open.CountAsync(c => c.IsWaitingForReply, ct);
        var newAssignments = await queue.CountAsync(c => c.AssignedAt >= lastWeek, ct);
        var focus = await open
            .OrderByDescending(c => c.NextDueAt <= now)
            .ThenByDescending(c => c.Priority == ComplaintPriority.Urgent)
            .ThenByDescending(c => !c.IsAssigned)
            .ThenBy(c => c.NextDueAt == null).ThenBy(c => c.NextDueAt)
            .ThenByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
            .Take(6).ToListAsync(ct);
        var recent = await queue.OrderByDescending(c => c.UpdatedAt ?? c.SubmittedAt)
            .ThenByDescending(c => c.Id).Take(5).ToListAsync(ct);

        http.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new
        {
            Total = overview?.Total ?? 0,
            Open = overview?.Open ?? 0,
            InProgress = overview?.InProgress ?? 0,
            Unassigned = overview?.Unassigned ?? 0,
            Urgent = overview?.Urgent ?? 0,
            Completed = overview?.Completed ?? 0,
            Resolved = overview?.Resolved ?? 0,
            Closed = overview?.Closed ?? 0,
            Overdue = overdue,
            AwaitingReply = awaitingReply,
            NewAssignments = newAssignments,
            AsOf = now,
            Focus = focus,
            Recent = recent
        });
    }

    private sealed record DashboardEvent(
        string Source, long Id, string Kind, DateTime OccurredAt, int? ComplaintId, string? Subject);

    private static async Task<IResult> GetActivityAsync(
        int organizationId, ClaimsPrincipal principal, HttpContext http, ComplaintDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
        var role = await GetRoleAsync(organizationId, userId, db, ct);
        var visible = GetVisibleComplaints(role, organizationId, userId, db);
        if (visible is null) return Results.Forbid();

        const int limit = 8;
        var submissions = await visible.OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
            .Take(limit).Select(c => new DashboardEvent("Submission", c.Id, "ComplaintSubmitted",
                c.SubmittedAt, c.Id, c.Subject)).ToListAsync(ct);
        var assignments = await (
            from h in db.ComplaintAssignmentHistory.AsNoTracking()
            join c in visible on h.ComplaintId equals c.Id
            where h.OrganizationId == organizationId
            orderby h.OccurredAt descending, h.Id descending
            select new DashboardEvent("Assignment", h.Id, "AssignmentChanged", h.OccurredAt, c.Id, c.Subject))
            .Take(limit).ToListAsync(ct);
        var lifecycle = await (
            from h in db.ComplaintLifecycleHistory.AsNoTracking()
            join c in visible on h.ComplaintId equals c.Id
            where h.OrganizationId == organizationId
            orderby h.OccurredAt descending, h.Id descending
            select new DashboardEvent("Lifecycle", h.Id, h.EventType, h.OccurredAt, c.Id, c.Subject))
            .Take(limit).ToListAsync(ct);
        var communication = await (
            from m in db.ComplaintMessages.AsNoTracking()
            join c in visible on m.ComplaintId equals c.Id
            where m.OrganizationId == organizationId &&
                (m.MessageType == "ComplainantResponse" || m.MessageType == "PublicReply")
            orderby m.CreatedAt descending, m.Id descending
            select new DashboardEvent("Communication", m.Id, m.MessageType, m.CreatedAt, c.Id, c.Subject))
            .Take(limit).ToListAsync(ct);

        IEnumerable<DashboardEvent> events = submissions.Concat(assignments).Concat(lifecycle).Concat(communication);
        if (OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewAuditLog))
        {
            string[] allowedKinds = [
                "ComplaintWorkflowPublished", "ComplaintSubmissionSettingsUpdated", "MembershipRoleChanged",
                "MembershipInvitationCreated", "MembershipInvitationDeliveryFailed", "MembershipDeactivated",
                "MembershipReactivated", "OrganizationProfileUpdated", "OrganizationPriorityOptionsUpdated"
            ];
            var administration = await db.OrganizationAuditEvents.AsNoTracking()
                .Where(e => e.OrganizationId == organizationId && allowedKinds.Contains(e.EventType))
                .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                .Take(limit).Select(e => new DashboardEvent("Administration", e.Id,
                    e.EventType, e.OccurredAt, null, null)).ToListAsync(ct);
            events = events.Concat(administration);
        }

        http.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(events.OrderByDescending(e => e.OccurredAt)
            .ThenBy(e => e.Source, StringComparer.Ordinal).ThenByDescending(e => e.Id)
            .Take(limit).Select(e => new
            {
                Key = $"{e.Source}:{e.Id}", e.Kind, e.OccurredAt, e.ComplaintId, e.Subject
            }));
    }

    private static async Task<IResult> GetMyComplaintsAsync(
        int? organizationId, int? page, ClaimsPrincipal principal, HttpContext http, ComplaintDbContext db, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var userId)) return Results.Unauthorized();
        var index = page ?? 1;
        if (index is < 1 or > 100_000 || organizationId is <= 0)
            return Results.BadRequest(new { message = "Invalid personal complaint filters." });
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && u.EmailConfirmed, ct))
            return Results.Forbid();

        var complaints = db.Complaints.AsNoTracking().Where(c => c.SubmittedByUserId == userId &&
            (organizationId == null || c.OrganizationId == organizationId));
        var overview = await complaints.GroupBy(c => 1).Select(g => new
        {
            Total = g.Count(),
            Resolved = g.Count(c => c.ResolvedAt != null && c.ClosedAt == null),
            Closed = g.Count(c => c.ClosedAt != null)
        }).SingleOrDefaultAsync(ct);
        var awaitingReply = await ToWorkItems(complaints, db)
            .CountAsync(c => c.IsOpen && c.IsWaitingForReply, ct);
        const int pageSize = 20;
        var summaries = complaints.Select(c => new
            {
                c.Id,
                Reference = c.PublicReference,
                c.Subject,
                c.Status,
                Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
                Initial = c.CurrentState != null && c.CurrentState.IsInitial,
                c.ResolvedAt,
                c.ClosedAt,
                c.SubmittedAt,
                Organization = c.Organization.Name,
                LastPublicReplyAt = db.ComplaintMessages
                    .Where(m => m.ComplaintId == c.Id && m.OrganizationId == c.OrganizationId && m.MessageType == "PublicReply")
                    .Max(m => (DateTime?)m.CreatedAt)
            });
        var rows = await summaries.OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
            .Skip((index - 1) * pageSize).Take(pageSize + 1).ToListAsync(ct);
        var recentReplies = await summaries.Where(c => c.LastPublicReplyAt != null)
            .OrderByDescending(c => c.LastPublicReplyAt).ThenByDescending(c => c.Id)
            .Take(5).ToListAsync(ct);

        http.Response.Headers.CacheControl = "private, no-store";
        return Results.Ok(new
        {
            Total = overview?.Total ?? 0,
            Resolved = overview?.Resolved ?? 0,
            Closed = overview?.Closed ?? 0,
            AwaitingReply = awaitingReply,
            RecentReplies = recentReplies.Select(c => new
            {
                c.Id, c.Reference, c.Subject, c.SubmittedAt, c.Organization, c.LastPublicReplyAt,
                Status = PublicComplaintAccess.StatusLabel(c.Stage, c.Initial, c.ResolvedAt, c.ClosedAt, c.Status)
            }),
            Items = rows.Take(pageSize).Select(c => new
            {
                c.Id, c.Reference, c.Subject, c.SubmittedAt, c.Organization, c.LastPublicReplyAt,
                Status = PublicComplaintAccess.StatusLabel(c.Stage, c.Initial, c.ResolvedAt, c.ClosedAt, c.Status)
            }),
            Page = index,
            HasMore = rows.Count > pageSize
        });
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out int userId) =>
        int.TryParse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub), out userId);
}
