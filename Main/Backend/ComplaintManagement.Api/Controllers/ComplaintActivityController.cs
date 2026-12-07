using ComplaintManagement.Application.Services.Activity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintActivityController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/activity")]
    public Task<IResult> GetActivityAsync(int organizationId, int complaintId, int? limit, string? cursor, CancellationToken ct, [FromServices] IComplaintActivityService service)
        => this.RunAsync(ctx => service.GetActivityAsync(ctx, organizationId, complaintId, limit, cursor, ct));
}
