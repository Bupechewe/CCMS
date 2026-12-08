using System.Globalization;
using System.Security.Claims;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace ComplaintManagement.Application.Services.Reporting;

public interface IReportExportService
{
    /// <summary>The report of the summary endpoint as a file. Every export is recorded before it is handed out.</summary>
    Task<ServiceResult> ExportAsync(RequestContext ctx, int organizationId, string? format,
        DateOnly? from, DateOnly? to, ComplaintCohortFilters filters, CancellationToken ct);
}

public sealed class ReportExportService(
    IOrganizationReportingService reports, IEnumerable<IReportWriter> writers, IApplicationDbContext db,
    TimeProvider clock) : IReportExportService
{
    public const string EventType = "ReportExported";
    private const string Unspecified = "Unspecified";

    public async Task<ServiceResult> ExportAsync(RequestContext ctx, int organizationId, string? format,
        DateOnly? from, DateOnly? to, ComplaintCohortFilters filters, CancellationToken ct)
    {
        // The summary decides who may see the report and which filters are acceptable; there is no second rule here.
        var summary = await reports.GetSummaryAsync(ctx, organizationId, from, to, filters, ct);
        if (summary.Value is not ReportSummaryResponse report) return summary;
        var writer = writers.SingleOrDefault(w => w.Format == format?.ToLowerInvariant());
        if (writer is null)
            return ServiceResults.BadRequest(new { message = "Choose csv, xlsx or pdf." });

        var document = await BuildAsync(report, filters, ct);
        var content = writer.Write(document);
        db.OrganizationAuditEvents.Add(new OrganizationAuditEvent
        {
            OrganizationId = organizationId,
            ActorUserId = int.Parse(ctx.User.FindFirstValue("sub")!, CultureInfo.InvariantCulture),
            EventType = EventType,
            Details = Describe(writer.Format, report, filters, document.RowCount),
            OccurredAt = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
        return ServiceResults.File(new MemoryStream(content), writer.ContentType,
            $"complaint-report-{Date(report.From)}-to-{Date(report.To)}.{writer.Format}");
    }

    // The view, the filters and the size. Never anything that was in the file.
    private static string Describe(string format, ReportSummaryResponse report, ComplaintCohortFilters filters, int rows)
    {
        var parts = new List<string>
        {
            "view=report", $"format={format}", $"from={Date(report.From)}", $"to={Date(report.To)}"
        };
        if (!string.IsNullOrWhiteSpace(filters.Status)) parts.Add($"status={filters.Status.Trim()}");
        if (!string.IsNullOrWhiteSpace(filters.Priority)) parts.Add($"priority={filters.Priority.Trim()}");
        if (filters.DepartmentId is int department) parts.Add($"departmentId={department}");
        if (filters.CategoryId is int category) parts.Add($"categoryId={category}");
        if (filters.HandlerId is int handler) parts.Add($"handlerId={handler}");
        parts.Add($"rows={rows}");
        return string.Join("; ", parts);
    }

    private async Task<ReportDocument> BuildAsync(
        ReportSummaryResponse report, ComplaintCohortFilters filters, CancellationToken ct)
    {
        var organizationId = report.OrganizationId;
        var name = await db.Organizations.AsNoTracking().Where(o => o.Id == organizationId)
            .Select(o => o.Name).SingleAsync(ct);
        var labels = await db.OrganizationPriorityOptions.AsNoTracking()
            .Where(p => p.OrganizationId == organizationId)
            .ToDictionaryAsync(p => p.Priority, p => p.Label, ct);
        string Priority(string priority) => labels.GetValueOrDefault(priority, priority);

        var overview = new List<IReadOnlyList<object?>>
        {
            Row("Organization", name),
            Row("From", Date(report.From)),
            Row("To", Date(report.To)),
            Row("Time zone", report.TimeZone),
            Row("Definition", report.Definition),
            Row("Report generated at UTC", report.AsOf.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture))
        };
        overview.AddRange(await FilterRowsAsync(organizationId, filters, Priority, ct));
        overview.AddRange(
        [
            Row("Currently open complaints", report.OpenComplaints),
            Row("Total complaints", report.TotalComplaints),
            Row("Unassigned complaints", report.UnassignedComplaints),
            Row("Currently resolved complaints", report.CurrentlyResolvedComplaints),
            Row("Currently closed complaints", report.CurrentlyClosedComplaints),
            Row("Ever resolved complaints", report.EverResolvedComplaints),
            Row("Reopened complaints", report.ReopenedComplaints),
            Row("Response compliance percent", report.SlaPerformance.Response.CompliancePercent),
            Row("Resolution compliance percent", report.SlaPerformance.Resolution.CompliancePercent),
            Row("Average hours to first response", report.SlaPerformance.AverageHoursToFirstResponse),
            Row("Average hours to first resolution", report.ResolutionPerformance.AverageHoursToFirstResolution),
            Row("Median hours to first resolution", report.ResolutionPerformance.MedianHoursToFirstResolution)
        ]);

        return new ReportDocument("Complaint report", name,
        [
            new(["Metric", "Value"], overview),
            new(["Status", "Count"], [.. report.ByStatus.Select(s => Row(s.Status, s.Count))]),
            new(["Priority", "Count"], [.. report.ByPriority.Select(p => Row(Priority(p.Priority), p.Count))]),
            new(["Category", "Count"], [.. report.ByCategory.Select(c => Row(c.CategoryName ?? Unspecified, c.Count))]),
            new(["Department", "Count", "Open count"],
                [.. report.ByDepartment.Select(d => Row(d.DepartmentName ?? Unspecified, d.Count, d.OpenCount))]),
            new(["Handler", "Assigned complaints", "Currently resolved", "Currently closed"],
                [.. report.HandlerWorkload.Select(h =>
                    Row(h.HandlerName, h.AssignedComplaints, h.CurrentlyResolved, h.CurrentlyClosed))]),
            new(["Daily date", "Submitted count"],
                [.. report.DailySubmissionTrend.Select(d => Row(Date(d.Date), d.Count))])
        ]);
    }

    // Names are looked up inside the organization only, so an id from elsewhere stays a number.
    private async Task<List<IReadOnlyList<object?>>> FilterRowsAsync(
        int organizationId, ComplaintCohortFilters filters, Func<string, string> priorityLabel, CancellationToken ct)
    {
        var rows = new List<IReadOnlyList<object?>>();
        if (!string.IsNullOrWhiteSpace(filters.Status)) rows.Add(Row("Status", filters.Status.Trim()));
        if (ComplaintPriority.TryNormalize(filters.Priority, out var priority))
            rows.Add(Row("Priority", priorityLabel(priority)));
        if (filters.DepartmentId is int departmentId)
            rows.Add(Row("Department", departmentId == 0 ? Unspecified : await db.OrganizationDepartments
                .Where(d => d.OrganizationId == organizationId && d.Id == departmentId)
                .Select(d => d.Name).SingleOrDefaultAsync(ct) ?? Number(departmentId)));
        if (filters.CategoryId is int categoryId)
            rows.Add(Row("Category", categoryId == 0 ? Unspecified : await db.ComplaintCategories
                .Where(c => c.OrganizationId == organizationId && c.Id == categoryId)
                .Select(c => c.Name).SingleOrDefaultAsync(ct) ?? Number(categoryId)));
        if (filters.HandlerId is int handlerId)
            rows.Add(Row("Handler", handlerId == 0 ? "Unassigned" : await db.Complaints
                .Where(c => c.OrganizationId == organizationId && c.AssignedToUserId == handlerId)
                .Select(c => c.AssignedToUser!.FullName).FirstOrDefaultAsync(ct) ?? Number(handlerId)));
        return rows;
    }

    private static IReadOnlyList<object?> Row(params object?[] cells) => cells;

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
