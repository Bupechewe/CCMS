using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Complaints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintWorkspaceController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/work-queue")]
    public Task<IResult> GetQueueAsync(int organizationId, [FromQuery] ComplaintCohortFilters filters, string? search, string? focus, string? sort, int? page, DateOnly? from, DateOnly? to, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetQueueAsync(ctx, organizationId, filters, search, focus, sort, page, from, to, ct));

    [HttpGet("organizations/{organizationId:int}/workspace")]
    public Task<IResult> GetWorkspaceAsync(int organizationId, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetWorkspaceAsync(ctx, organizationId, ct));

    [HttpGet("organizations/{organizationId:int}/workspace/activity")]
    public Task<IResult> GetActivityAsync(int organizationId, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetActivityAsync(ctx, organizationId, ct));

    [HttpGet("me/complaints")]
    public Task<IResult> GetMyComplaintsAsync(int? organizationId, int? page, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetMyComplaintsAsync(ctx, organizationId, page, ct));
}
