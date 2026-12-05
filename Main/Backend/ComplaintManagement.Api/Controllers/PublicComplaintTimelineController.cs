using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[AllowAnonymous]
[EnableRateLimiting("public-intake")]
public sealed class PublicComplaintTimelineController : ControllerBase
{
    public sealed record Cursor(int ComplaintId, long Ticks, int Source, long Id);
    public sealed record TimelineItem(int Source, long RowId, DateTime OccurredAt, string Kind, string? Status, string? Body);



    [HttpGet("public/complaints/{reference}/timeline")]
    public async Task<IResult> GetAsync(string reference, string? before, [FromServices] IApplicationDbContext db, [FromServices] IDataProtectionProvider protectionProvider, CancellationToken ct)
    {
        HttpContext.Response.Headers.CacheControl = "private, no-store";
        var complaint = await PublicComplaintAccess.VisibleComplaints(reference, HttpContext, db).AsNoTracking()
            .Select(c => new
            {
                c.Id, c.OrganizationId, c.IsAnonymous, c.Subject, c.SubmittedAt, c.ResolvedAt, c.ClosedAt, c.Status,
                Stage = c.CurrentState == null ? null : c.CurrentState.LifecycleStage,
                Initial = c.CurrentState != null && c.CurrentState.IsInitial
            }).SingleOrDefaultAsync(ct);
        if (complaint is null) return Results.NotFound();

        var protector = protectionProvider.CreateProtector("CCMS.PublicComplaintTimeline.v1");
        var cursor = ParseCursor(before, complaint.Id, protector);
        if (before is not null && cursor is null)
            return Results.BadRequest(new { message = "Invalid timeline cursor." });

        var beforeAt = cursor is null ? DateTime.MaxValue : new DateTime(cursor.Ticks, DateTimeKind.Utc);
        var beforeSource = cursor?.Source ?? int.MaxValue;
        var beforeId = cursor?.Id ?? long.MaxValue;
        const int take = 21;

        var events = new List<TimelineItem>();
        if (complaint.SubmittedAt < beforeAt || (complaint.SubmittedAt == beforeAt && beforeSource > 0))
            events.Add(new TimelineItem(0, complaint.Id, complaint.SubmittedAt, "Submitted", "Submitted", null));

        // Compare the exposed status for both states. Movements between internal
        // states with the same public meaning do not create public activity.
        var changes = await (
            from history in db.ComplaintLifecycleHistory.AsNoTracking()
            where history.OrganizationId == complaint.OrganizationId && history.ComplaintId == complaint.Id &&
                (history.OccurredAt < beforeAt || (history.OccurredAt == beforeAt &&
                    (beforeSource > 1 || (beforeSource == 1 && history.Id < beforeId))))
            join target in db.WorkflowStates on history.ToWorkflowStateId equals target.Id
            join origin in db.WorkflowStates on history.FromWorkflowStateId equals origin.Id into origins
            from origin in origins.DefaultIfEmpty()
            where origin == null || origin.LifecycleStage != target.LifecycleStage ||
                (target.LifecycleStage == "Active" && origin.IsInitial != target.IsInitial)
            orderby history.OccurredAt descending, history.Id descending
            select new { history.Id, history.OccurredAt, history.EventType, target.LifecycleStage, target.IsInitial })
            .Take(take).ToListAsync(ct);
        events.AddRange(changes.Select(change => new TimelineItem(1, change.Id, change.OccurredAt,
            change.EventType == "Reopened" ? "Reopened" : "StatusChanged",
            PublicComplaintAccess.StatusLabel(change.LifecycleStage, change.IsInitial), null)));

        var replies = await db.ComplaintMessages.AsNoTracking()
            .Where(m => m.OrganizationId == complaint.OrganizationId && m.ComplaintId == complaint.Id &&
                (m.MessageType == "PublicReply" || m.MessageType == "ComplainantResponse") &&
                (m.CreatedAt < beforeAt || (m.CreatedAt == beforeAt &&
                    (beforeSource > 2 || (beforeSource == 2 && m.Id < beforeId)))))
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id)
            .Take(take)
            .Select(m => new TimelineItem(2, m.Id, m.CreatedAt, m.MessageType, null, m.Body))
            .ToListAsync(ct);
        events.AddRange(replies);

        var items = events.OrderByDescending(item => item.OccurredAt)
            .ThenByDescending(item => item.Source).ThenByDescending(item => item.RowId)
            .Take(take).ToArray();
        var page = items.Take(take - 1).ToArray();
        var nextCursor = items.Length == take
            ? protector.Protect(JsonSerializer.Serialize(
                new Cursor(complaint.Id, page[^1].OccurredAt.Ticks, page[^1].Source, page[^1].RowId)))
            : null;

        var status = PublicComplaintAccess.StatusLabel(complaint.Stage, complaint.Initial,
            complaint.ResolvedAt, complaint.ClosedAt, complaint.Status);
        await PublicComplaintAccess.AuditAnonymousReadAsync(db, complaint.OrganizationId, complaint.Id, complaint.IsAnonymous, ct);
        return Results.Ok(new
        {
            complaint.Subject, Status = status, complaint.SubmittedAt,
            NextCursor = nextCursor,
            Items = page.Select(item => new { item.Kind, item.Status, item.Body, item.OccurredAt })
        });
    }

    private static Cursor? ParseCursor(string? input, int complaintId, IDataProtector protector)
    {
        if (input is null || input.Length is < 1 or > 512) return null;
        try
        {
            var cursor = JsonSerializer.Deserialize<Cursor>(protector.Unprotect(input));
            return cursor is { Source: >= 0 and <= 2, Id: > 0, Ticks: >= 0 } &&
                cursor.ComplaintId == complaintId && cursor.Ticks <= DateTime.MaxValue.Ticks ? cursor : null;
        }
        catch (Exception ex) when (ex is FormatException or JsonException or CryptographicException)
        {
            return null;
        }
    }
}
