using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Filters;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
[NoStoreResponse]
public sealed class OrganizationReportingController : ControllerBase
{
    /// <summary>The choices available when filtering reports.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ReportFiltersResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/reports/filters")]
    public Task<IResult> GetFiltersAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationReportingService service)
        => this.RunAsync(ctx => service.GetFiltersAsync(ctx, organizationId, ct));

    /// <summary>Counts and performance for a date range.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ReportSummaryResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/reports/summary")]
    public Task<IResult> GetSummaryAsync(int organizationId, DateOnly? from, DateOnly? to, [FromQuery] ComplaintCohortFilters filters, CancellationToken ct, [FromServices] IOrganizationReportingService service)
        => this.RunAsync(ctx => service.GetSummaryAsync(ctx, organizationId, from, to, filters, ct));

    /// <summary>The report as a CSV, Excel or PDF file, with the same filters. Every export is recorded.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<FileContentResult>(200, "text/csv", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "application/pdf")]
    [ProducesResponseType<ApiProblem>(429, "application/problem+json")]
    [HttpGet("organizations/{organizationId:int}/reports/export")]
    [EnableRateLimiting("export")]
    public Task<IResult> ExportAsync(int organizationId, string? format, DateOnly? from, DateOnly? to, [FromQuery] ComplaintCohortFilters filters, CancellationToken ct, [FromServices] IReportExportService exports)
        => this.RunAsync(ctx => exports.ExportAsync(ctx, organizationId, format, from, to, filters, ct));
}
