using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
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
}
