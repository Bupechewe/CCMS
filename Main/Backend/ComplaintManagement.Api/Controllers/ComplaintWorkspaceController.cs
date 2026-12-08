using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Complaints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintWorkspaceController : ControllerBase
{
    /// <summary>A filtered work queue.</summary>
    /// <remarks>Access: Owner, Administrator or Member (all complaints); ComplaintHandler (assigned only).</remarks>
    [ProducesResponseType<QueueResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/work-queue")]
    [EnableRateLimiting("queue-search")]
    public Task<IResult> GetQueueAsync(int organizationId, [FromQuery] ComplaintCohortFilters filters, string? search, string? focus, string? sort, int? page, DateOnly? from, DateOnly? to, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetQueueAsync(ctx, organizationId, filters, search, focus, sort, page, from, to, ct));

    /// <summary>Dashboard counts and priority work.</summary>
    /// <remarks>Access: Owner, Administrator or Member (all complaints); ComplaintHandler (assigned only).</remarks>
    [ProducesResponseType<WorkspaceResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/workspace")]
    public Task<IResult> GetWorkspaceAsync(int organizationId, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetWorkspaceAsync(ctx, organizationId, ct));

    /// <summary>Recent activity for the dashboard.</summary>
    /// <remarks>Access: Owner, Administrator or Member (all complaints); ComplaintHandler (assigned only). Administration events need audit-log permission.</remarks>
    [ProducesResponseType<WorkspaceEvent[]>(200)]
    [HttpGet("organizations/{organizationId:int}/workspace/activity")]
    public Task<IResult> GetActivityAsync(int organizationId, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetActivityAsync(ctx, organizationId, ct));

    /// <summary>Your own complaints across organizations.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<MyComplaintsResponse>(200)]
    [HttpGet("me/complaints")]
    public Task<IResult> GetMyComplaintsAsync(int? organizationId, int? page, CancellationToken ct, [FromServices] IComplaintWorkspaceService service)
        => this.RunAsync(ctx => service.GetMyComplaintsAsync(ctx, organizationId, page, ct));
}
