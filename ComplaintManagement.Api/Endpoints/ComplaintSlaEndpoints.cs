using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using ComplaintManagement.Api.Data;
using ComplaintManagement.Api.Security;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Api.Endpoints;

public static class ComplaintSlaEndpoints
{
    public static void MapComplaintSlaEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
            "/api/organizations/{organizationId:int}/complaints/{complaintId:int}/sla",
            GetSlaAsync)
            .RequireAuthorization()
            .WithTags("Complaint SLA");
    }

    private static async Task<IResult> GetSlaAsync(
        int organizationId,
        int complaintId,
        ClaimsPrincipal principal,
        ComplaintDbContext db,
        CancellationToken ct)
    {
        if (!int.TryParse(
                principal.FindFirstValue(JwtRegisteredClaimNames.Sub),
                out var userId))
            return Results.Unauthorized();

        var membership = await db.OrganizationMemberships
            .AsNoTracking()
            .Where(m =>
                m.OrganizationId == organizationId &&
                m.UserId == userId &&
                m.IsActive &&
                m.Organization.IsActive &&
                m.User.IsActive &&
                m.User.EmailConfirmed)
            .Select(m => m.Role)
            .SingleOrDefaultAsync(ct);

        if (membership is null)
            return Results.Forbid();

        var canViewAll = OrganizationRolePermissions.HasPermission(
            membership,
            OrganizationPermission.ViewOrganizationComplaints);

        var canViewAssigned = OrganizationRolePermissions.HasPermission(
            membership,
            OrganizationPermission.ViewAssignedComplaints);

        var canViewOwn = OrganizationRolePermissions.HasPermission(
            membership,
            OrganizationPermission.TrackOwnComplaints);

        if (!canViewAll && !canViewAssigned && !canViewOwn)
            return Results.Forbid();

        var complaintQuery = db.Complaints
            .AsNoTracking()
            .Where(c =>
                c.Id == complaintId &&
                c.OrganizationId == organizationId);

        if (!canViewAll)
        {
            if (canViewAssigned)
                complaintQuery = complaintQuery.Where(
                    c => c.AssignedToUserId == userId);
            else
                complaintQuery = complaintQuery.Where(
                    c => c.SubmittedByUserId == userId);
        }

        var exists = await complaintQuery.AnyAsync(ct);

        // Do not expose the existence of unauthorized complaints.
        if (!exists)
            return Results.NotFound();

        var cycles = await db.ComplaintSlas
            .AsNoTracking()
            .Where(s =>
                s.OrganizationId == organizationId &&
                s.ComplaintId == complaintId)
            .OrderBy(s => s.CycleNumber)
            .Select(s => new
            {
                s.Id,
                s.CycleNumber,
                s.StartedAt,
                s.ResponseTargetMinutes,
                s.ResolutionTargetMinutes,
                s.ResponseDueAt,
                s.ResolutionDueAt,
                s.FirstResponseAt,
                s.ResolvedAt,
                s.EndedAt
            })
            .ToListAsync(ct);

        var escalations = await db.ComplaintSlaEscalations
            .AsNoTracking()
            .Where(e =>
                e.OrganizationId == organizationId &&
                e.ComplaintId == complaintId)
            .OrderBy(e => e.EscalatedAt)
            .ThenBy(e => e.Id)
            .Select(e => new
            {
                e.ComplaintSlaId,
                e.DeadlineType,
                e.DueAt,
                e.EscalatedAt
            })
            .ToListAsync(ct);

        var now = DateTime.UtcNow;

        var results = cycles.Select(s => new
        {
            s.Id,
            s.CycleNumber,
            s.StartedAt,
            s.ResponseTargetMinutes,
            s.ResolutionTargetMinutes,
            s.ResponseDueAt,
            s.ResolutionDueAt,
            s.FirstResponseAt,
            s.ResolvedAt,
            s.EndedAt,
            IsCurrent = s.EndedAt == null &&
                        s.Id == cycles[^1].Id,
            ResponseOverdue =
                (s.FirstResponseAt == null ||
                 s.FirstResponseAt > s.ResponseDueAt) &&
                (s.EndedAt == null ||
                 s.EndedAt > s.ResponseDueAt) &&
                s.ResponseDueAt <= now,
            ResolutionOverdue =
                (s.ResolvedAt == null ||
                 s.ResolvedAt > s.ResolutionDueAt) &&
                (s.EndedAt == null ||
                 s.EndedAt > s.ResolutionDueAt) &&
                s.ResolutionDueAt <= now,
            Escalations = escalations
                .Where(e => e.ComplaintSlaId == s.Id)
                .Select(e => new
                {
                    e.DeadlineType,
                    e.DueAt,
                    e.EscalatedAt
                })
                .ToArray()
        }).ToArray();

        return Results.Ok(new
        {
            OrganizationId = organizationId,
            ComplaintId = complaintId,
            TimeBasis = "UTC calendar minutes",
            HasSla = results.Length > 0,
            Cycles = results
        });
    }
}
