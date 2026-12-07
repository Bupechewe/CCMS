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
    [HttpGet("organizations/{organizationId:int}/reports/filters")]
    public Task<IResult> GetFiltersAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationReportingService service)
        => this.RunAsync(ctx => service.GetFiltersAsync(ctx, organizationId, ct));

    [HttpGet("organizations/{organizationId:int}/reports/summary")]
    public Task<IResult> GetSummaryAsync(int organizationId, DateOnly? from, DateOnly? to, [FromQuery] ComplaintCohortFilters filters, CancellationToken ct, [FromServices] IOrganizationReportingService service)
        => this.RunAsync(ctx => service.GetSummaryAsync(ctx, organizationId, from, to, filters, ct));
}
