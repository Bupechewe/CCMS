using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Complaints;

public interface IComplaintSlaManagementService
{
    Task<ServiceResult> GetSlaAsync(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct);
}

public sealed class ComplaintSlaManagementService(IApplicationDbContext db) : IComplaintSlaManagementService
{
    public async Task<ServiceResult> GetSlaAsync(RequestContext ctx, int organizationId, int complaintId, CancellationToken ct)
    {
        if (!int.TryParse(
                ctx.User.FindFirstValue("sub"),
                out var userId))
            return ServiceResults.Unauthorized();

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
            return ServiceResults.Forbid();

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
            return ServiceResults.Forbid();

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
            return ServiceResults.NotFound();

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

        return ServiceResults.Ok(new
        {
            OrganizationId = organizationId,
            ComplaintId = complaintId,
            TimeBasis = "UTC calendar minutes",
            HasSla = results.Length > 0,
            Cycles = results
        });
    }
}
