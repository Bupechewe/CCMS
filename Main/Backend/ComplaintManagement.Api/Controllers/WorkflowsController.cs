using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Services.Complaints;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class WorkflowsController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/workflows")]
    public Task<IResult> GetOrganizationsWorkflows(int organizationId, CancellationToken ct, [FromServices] IWorkflowService service)
        => this.RunAsync(ctx => service.GetOrganizationsWorkflows(ctx, organizationId, ct));

    [HttpPatch("organizations/{organizationId:int}/workflows/states/{stateId:int}/lifecycle-stage")]
    public Task<IResult> PatchOrganizationsWorkflowsStatesLifecycleStage(int organizationId, int stateId, [FromBody] UpdateWorkflowStateLifecycleStageRequest request, CancellationToken ct, [FromServices] IWorkflowService service)
        => this.RunAsync(ctx => service.PatchOrganizationsWorkflowsStatesLifecycleStage(ctx, organizationId, stateId, request, ct));
}
