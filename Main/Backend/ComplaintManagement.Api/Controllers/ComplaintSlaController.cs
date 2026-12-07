using ComplaintManagement.Application.Services.Complaints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintSlaController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/sla")]
    public Task<IResult> GetSlaAsync(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintSlaManagementService service)
        => this.RunAsync(ctx => service.GetSlaAsync(ctx, organizationId, complaintId, ct));
}
