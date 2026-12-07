using ComplaintManagement.Application.Services.Complaints;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class WorkflowPublicationController : ControllerBase
{
    [HttpPost("organizations/{organizationId:int}/workflows/publish")]
    public Task<IResult> PublishAsync(int organizationId, [FromBody] PublishWorkflowRequest request, CancellationToken ct, [FromServices] IWorkflowPublicationService service)
        => this.RunAsync(ctx => service.PublishAsync(ctx, organizationId, request, ct));
}
