using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Activity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintActivityController : ControllerBase
{
    /// <summary>The staff history of one complaint.</summary>
    /// <remarks>Access: Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<CaseActivityResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/activity")]
    public Task<IResult> GetActivityAsync(int organizationId, int complaintId, int? limit, string? cursor, CancellationToken ct, [FromServices] IComplaintActivityService service)
        => this.RunAsync(ctx => service.GetActivityAsync(ctx, organizationId, complaintId, limit, cursor, ct));
}
