using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Security;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Security.Claims;
using static ComplaintManagement.Application.Common.ServiceHelpers;

namespace ComplaintManagement.Application.Services.Reporting;

public interface IOrganizationReportingService
{
    Task<ServiceResult> GetFiltersAsync(RequestContext ctx, int organizationId, CancellationToken ct);
    Task<ServiceResult> GetSummaryAsync(RequestContext ctx, int organizationId, DateOnly? from, DateOnly? to, ComplaintCohortFilters filters, CancellationToken ct);
}

public sealed class OrganizationReportingService(IApplicationDbContext db, IOptions<ReportingOptions> reporting) : IOrganizationReportingService
{
    private TimeZoneInfo ReportZone() => ReportingTime.Zone(reporting.Value);

    public async Task<ServiceResult> GetFiltersAsync(RequestContext ctx, int organizationId, CancellationToken ct)
    {
        if (!int.TryParse(ctx.User.FindFirstValue("sub"), out var userId))
            return ServiceResults.Unauthorized();
        if (!await CanViewReportsAsync(organizationId, userId, db, ct))
            return ServiceResults.Forbid();

        var complaints = db.Complaints.AsNoTracking().Where(c => c.OrganizationId == organizationId);
        var statuses = await complaints.Select(c => c.Status).Distinct().OrderBy(s => s).ToListAsync(ct);
        var departments = await db.OrganizationDepartments.AsNoTracking()
            .Where(d => d.OrganizationId == organizationId)
            .OrderBy(d => d.Name).ThenBy(d => d.Id).Select(d => new { d.Id, d.Name }).ToListAsync(ct);
        var categories = await db.ComplaintCategories.AsNoTracking()
            .Where(c => c.OrganizationId == organizationId)
            .OrderBy(c => c.Name).ThenBy(c => c.Id).Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var handlers = await complaints.Where(c => c.AssignedToUser != null)
            .Select(c => new { Id = c.AssignedToUserId!.Value, Name = c.AssignedToUser!.FullName })
            .Distinct().OrderBy(h => h.Name).ThenBy(h => h.Id).ToListAsync(ct);

        ctx.NoStore();
        return ServiceResults.Ok(new { Statuses = statuses, Priorities = ComplaintPriority.Levels, Departments = departments, Categories = categories, Handlers = handlers });
    }

    public async Task<ServiceResult> GetSummaryAsync(RequestContext ctx, int organizationId, DateOnly? from, DateOnly? to, ComplaintCohortFilters filters, CancellationToken ct)
    {
        if (organizationId <= 0)
            return ServiceResults.BadRequest(new
            {
                message = "Invalid organization."
            });

        if (!int.TryParse(
                ctx.User.FindFirstValue("sub"),
                out var userId))
        {
            return ServiceResults.Unauthorized();
        }

        if (!await CanViewReportsAsync(organizationId, userId, db, ct))
            return ServiceResults.Forbid();
        if (!filters.IsValid)
            return ServiceResults.BadRequest(new { message = "Invalid complaint report filters." });

        var zone = ReportZone();
        var today = ReportingTime.Today(zone);
        var startDate = from ?? today.AddDays(-29);
        var endDate = to ?? today;

        if (startDate > endDate ||
            endDate.DayNumber - startDate.DayNumber > 365 ||
            endDate == DateOnly.MaxValue)
        {
            return ServiceResults.BadRequest(new
            {
                message = "Date range must be valid and no longer than 366 days."
            });
        }

        // Day boundaries are local midnights in the report time zone, converted to UTC for the database.
        var startUtc = ReportingTime.LocalMidnightUtc(startDate, zone);

        var endExclusiveUtc = ReportingTime.LocalMidnightUtc(endDate.AddDays(1), zone);

        // The report represents complaints submitted within this
        // UTC date window. Status and assignment are current values.
        var complaints = filters.Apply(db.Complaints.AsNoTracking()
            .Where(c => c.OrganizationId == organizationId &&
                c.SubmittedAt >= startUtc && c.SubmittedAt < endExclusiveUtc));

        var overview = await complaints
            .GroupBy(c => 1)
            .Select(g => new
            {
                Total = g.Count(),
                Open = g.Count(c => c.CurrentState == null
                    ? c.ResolvedAt == null && c.ClosedAt == null
                    : c.CurrentState.LifecycleStage == "Active"),
                Assigned = g.Count(c => c.AssignedToUserId != null),
                Unassigned = g.Count(c => c.AssignedToUserId == null),
                CurrentlyResolved = g.Count(c => c.CurrentState == null
                    ? c.ResolvedAt != null && c.ClosedAt == null
                    : c.CurrentState.LifecycleStage == "Resolved"),
                CurrentlyClosed = g.Count(c => c.CurrentState == null
                    ? c.ClosedAt != null : c.CurrentState.LifecycleStage == "Closed")
            })
            .SingleOrDefaultAsync(ct);

        var byStatus = await complaints
            .GroupBy(c => c.Status)
            .Select(g => new
            {
                Status = g.Key,
                Count = g.Count()
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Status)
            .ToListAsync(ct);

        var byPriority = await complaints
            .GroupBy(c => c.Priority)
            .Select(g => new
            {
                Priority = g.Key,
                Count = g.Count()
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.Priority)
            .ToListAsync(ct);

        var byCategory = await complaints
            .GroupBy(c => new
            {
                c.CategoryId,
                Name = c.Category == null
                    ? null
                    : c.Category.Name
            })
            .Select(g => new
            {
                g.Key.CategoryId,
                CategoryName = g.Key.Name,
                Count = g.Count()
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.CategoryId)
            .ToListAsync(ct);

        var byDepartment = await complaints
            .GroupBy(c => new
            {
                c.DepartmentId,
                Name = c.Department == null
                    ? null
                    : c.Department.Name
            })
            .Select(g => new
            {
                g.Key.DepartmentId,
                DepartmentName = g.Key.Name,
                Count = g.Count(),
                OpenCount = g.Count(c => c.CurrentState == null
                    ? c.ResolvedAt == null && c.ClosedAt == null
                    : c.CurrentState.LifecycleStage == "Active")
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.DepartmentId)
            .ToListAsync(ct);


        // Every historical count below uses the same submitted-date
        // complaint cohort as the summary above.

        var everResolvedCount = await complaints.CountAsync(c =>
            c.ResolvedAt != null ||
            c.ClosedAt != null ||
            db.ComplaintLifecycleHistory.Any(h =>
                h.OrganizationId == organizationId &&
                h.ComplaintId == c.Id &&
                (h.EventType == "Resolved" ||
                 h.EventType == "Closed")), ct);

        var reopenedCount = await complaints.CountAsync(c =>
            db.ComplaintLifecycleHistory.Any(h =>
                h.OrganizationId == organizationId &&
                h.ComplaintId == c.Id &&
                h.EventType == "Reopened"), ct);

        // SQL Server aggregates the submitted complaints by local date. The zone's offset at the start of the
        // range is applied to every row, which is exact for zones without daylight saving such as Africa/Lusaka.
        var offsetMinutes = (int)zone.GetUtcOffset(startUtc).TotalMinutes;
        var dailyCounts = await complaints
            .GroupBy(c => c.SubmittedAt.AddMinutes(offsetMinutes).Date)
            .Select(g => new
            {
                Day = g.Key,
                Count = g.Count()
            })
            .ToListAsync(ct);

        // Fill missing dates so a chart displays genuine zero-count days.
        var countsByDay = dailyCounts.ToDictionary(
            x => DateOnly.FromDateTime(x.Day),
            x => x.Count);

        var dailyTrend = Enumerable
            .Range(0, endDate.DayNumber - startDate.DayNumber + 1)
            .Select(offset =>
            {
                var day = startDate.AddDays(offset);
                return new
                {
                    Date = day,
                    Count = countsByDay.GetValueOrDefault(day)
                };
            })
            .ToArray();

        // Current workload, not historical assignment activity.
        // Only handler names and aggregate counts are returned.
        var handlerWorkload = await complaints
            .Where(c => c.AssignedToUserId != null)
            .GroupBy(c => new { Id = c.AssignedToUserId!.Value, Name = c.AssignedToUser!.FullName })
            .Select(g => new
            {
                HandlerUserId = g.Key.Id,
                HandlerName = g.Key.Name,
                AssignedComplaints = g.Count(),
                CurrentlyResolved = g.Count(c =>
                    c.ResolvedAt != null && c.ClosedAt == null),
                CurrentlyClosed = g.Count(c =>
                    c.ClosedAt != null)
            })
            .OrderByDescending(x => x.AssignedComplaints)
            .ThenBy(x => x.HandlerUserId)
            .ToListAsync(ct);

        var cohortEvents = db.ComplaintLifecycleHistory
            .AsNoTracking()
            .Where(h =>
                h.OrganizationId == organizationId &&
                complaints.Any(c => c.Id == h.ComplaintId));

        var resolvedEventCount = await cohortEvents.CountAsync(
            h => h.EventType == "Resolved", ct);

        var reopenedEventCount = await cohortEvents.CountAsync(
            h => h.EventType == "Reopened", ct);

        // Each complaint contributes at most once, even if it has
        // resolved, reopened, and resolved again.
        var firstResolutionEvents = db.ComplaintLifecycleHistory
            .AsNoTracking()
            .Where(h =>
                h.OrganizationId == organizationId &&
                (h.EventType == "Resolved" ||
                 h.EventType == "Closed"))
            .GroupBy(h => h.ComplaintId)
            .Select(g => new
            {
                ComplaintId = g.Key,
                FirstResolvedAt = g.Min(h => h.OccurredAt)
            });

        var resolutionHours =
            from complaint in complaints
            join first in firstResolutionEvents on complaint.Id equals first.ComplaintId
            where first.FirstResolvedAt >= complaint.SubmittedAt
            select (double)EF.Functions.DateDiffSecond(complaint.SubmittedAt, first.FirstResolvedAt) / 3600.0;
        var firstResolution = await resolutionHours.GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), AverageHours = g.Average() })
            .SingleOrDefaultAsync(ct);
        double? medianHours = null;
        if (firstResolution is { Count: > 0 })
        {
            var center = await resolutionHours.OrderBy(hours => hours)
                .Skip((firstResolution.Count - 1) / 2).Take(2 - firstResolution.Count % 2)
                .ToListAsync(ct);
            if (center.Count > 0)
                medianHours = center.Average();
        }

        // SLA performance uses the same submitted-date complaint cohort.
        // A reopened complaint may contribute multiple SLA cycles.
        // Historical breaches remain breaches after late completion.
        var reportNow = DateTime.UtcNow;

        var slaCycles = db.ComplaintSlas
            .AsNoTracking()
            .Where(s =>
                s.OrganizationId == organizationId &&
                complaints.Any(c => c.Id == s.ComplaintId));

        var slaPerformance = await slaCycles
            .GroupBy(s => 1)
            .Select(g => new
            {
                TotalCycles = g.Count(),

                ResponseMet = g.Count(s =>
                    s.FirstResponseAt != null &&
                    s.FirstResponseAt <= s.ResponseDueAt),

                ResponseBreached = g.Count(s =>
                    s.ResponseDueAt <= reportNow &&
                    (s.EndedAt == null ||
                     s.EndedAt > s.ResponseDueAt) &&
                    (s.FirstResponseAt == null ||
                     s.FirstResponseAt > s.ResponseDueAt)),

                ResponsePending = g.Count(s =>
                    s.EndedAt == null &&
                    s.ResponseDueAt > reportNow &&
                    s.FirstResponseAt == null),

                ResponseEndedBeforeDeadline = g.Count(s =>
                    s.EndedAt != null &&
                    s.EndedAt <= s.ResponseDueAt &&
                    (s.FirstResponseAt == null ||
                     s.FirstResponseAt > s.ResponseDueAt)),

                ResolutionMet = g.Count(s =>
                    s.ResolvedAt != null &&
                    s.ResolvedAt <= s.ResolutionDueAt),

                ResolutionBreached = g.Count(s =>
                    s.ResolutionDueAt <= reportNow &&
                    (s.EndedAt == null ||
                     s.EndedAt > s.ResolutionDueAt) &&
                    (s.ResolvedAt == null ||
                     s.ResolvedAt > s.ResolutionDueAt)),

                ResolutionPending = g.Count(s =>
                    s.EndedAt == null &&
                    s.ResolutionDueAt > reportNow &&
                    s.ResolvedAt == null),

                ResolutionEndedBeforeDeadline = g.Count(s =>
                    s.EndedAt != null &&
                    s.EndedAt <= s.ResolutionDueAt &&
                    (s.ResolvedAt == null ||
                     s.ResolvedAt > s.ResolutionDueAt)),

                FirstResponsesRecorded = g.Count(s =>
                    s.FirstResponseAt != null &&
                    s.FirstResponseAt >= s.StartedAt),

                AverageHoursToFirstResponse = g
                    .Where(s =>
                        s.FirstResponseAt != null &&
                        s.FirstResponseAt >= s.StartedAt)
                    .Average(s =>
                        (double?)EF.Functions.DateDiffSecond(
                            s.StartedAt,
                            s.FirstResponseAt!.Value) / 3600.0)
            })
            .SingleOrDefaultAsync(ct);

        ctx.NoStore();
        return ServiceResults.Ok(new
        {
            OrganizationId = organizationId,
            AsOf = reportNow,
            From = startDate,
            To = endDate,
            TimeZone = zone.Id,
            Definition = "Complaints submitted within the date range; current status and assignment.",
            TotalComplaints = overview?.Total ?? 0,
            OpenComplaints = overview?.Open ?? 0,
            AssignedComplaints = overview?.Assigned ?? 0,
            UnassignedComplaints = overview?.Unassigned ?? 0,
            EverResolvedComplaints = everResolvedCount,
            CurrentlyResolvedComplaints = overview?.CurrentlyResolved ?? 0,
            CurrentlyClosedComplaints = overview?.CurrentlyClosed ?? 0,
            ReopenedComplaints = reopenedCount,
            SlaPerformance = new
            {
                TotalCycles = slaPerformance?.TotalCycles ?? 0,
                FirstResponsesRecorded =
                    slaPerformance?.FirstResponsesRecorded ?? 0,
                AverageHoursToFirstResponse =
                    slaPerformance?.AverageHoursToFirstResponse,
                Response = new
                {
                    CompliancePercent =
                        (slaPerformance?.ResponseMet ?? 0) +
                        (slaPerformance?.ResponseBreached ?? 0) == 0
                            ? (double?)null
                            : 100.0 *
                              (slaPerformance?.ResponseMet ?? 0) /
                              ((slaPerformance?.ResponseMet ?? 0) +
                               (slaPerformance?.ResponseBreached ?? 0)),
                    Met = slaPerformance?.ResponseMet ?? 0,
                    Breached = slaPerformance?.ResponseBreached ?? 0,
                    Pending = slaPerformance?.ResponsePending ?? 0,
                    EndedBeforeDeadline =
                        slaPerformance?.ResponseEndedBeforeDeadline ?? 0
                },
                Resolution = new
                {
                    CompliancePercent =
                        (slaPerformance?.ResolutionMet ?? 0) +
                        (slaPerformance?.ResolutionBreached ?? 0) == 0
                            ? (double?)null
                            : 100.0 *
                              (slaPerformance?.ResolutionMet ?? 0) /
                              ((slaPerformance?.ResolutionMet ?? 0) +
                               (slaPerformance?.ResolutionBreached ?? 0)),
                    Met = slaPerformance?.ResolutionMet ?? 0,
                    Breached = slaPerformance?.ResolutionBreached ?? 0,
                    Pending = slaPerformance?.ResolutionPending ?? 0,
                    EndedBeforeDeadline =
                        slaPerformance?.ResolutionEndedBeforeDeadline ?? 0
                }
            },
            ResolutionPerformance = new
            {
                ComplaintsWithFirstResolution = firstResolution?.Count ?? 0,
                AverageHoursToFirstResolution = firstResolution?.AverageHours,
                MedianHoursToFirstResolution = medianHours,
                ResolvedTransitionCount = resolvedEventCount,
                ReopenedTransitionCount = reopenedEventCount
            },
            DailySubmissionTrend = dailyTrend,
            HandlerWorkload = handlerWorkload,
            ByStatus = byStatus,
            ByPriority = byPriority,
            ByCategory = byCategory,
            ByDepartment = byDepartment
        });
    }

    private static async Task<bool> CanViewReportsAsync(
        int organizationId, int userId, IApplicationDbContext db, CancellationToken ct)
    {
        var role = await db.OrganizationMemberships.AsNoTracking()
            .Where(m => m.OrganizationId == organizationId && m.UserId == userId &&
                m.IsActive && m.Organization.IsActive && m.User.IsActive && m.User.EmailConfirmed)
            .Select(m => m.Role).SingleOrDefaultAsync(ct);
        return OrganizationRolePermissions.HasPermission(role, OrganizationPermission.ViewReports);
    }
}
