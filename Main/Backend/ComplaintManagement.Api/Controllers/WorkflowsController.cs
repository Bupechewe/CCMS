using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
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
    /// <summary>List workflows with their states and transitions.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<WorkflowDefinitionResponse[]>(200)]
    [HttpGet("organizations/{organizationId:int}/workflows")]
    public Task<IResult> GetOrganizationsWorkflows(int organizationId, CancellationToken ct, [FromServices] IWorkflowService service)
        => this.RunAsync(ctx => service.GetOrganizationsWorkflows(ctx, organizationId, ct));

    /// <summary>Set which lifecycle stage a workflow state belongs to.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<LifecycleStageChangedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPatch("organizations/{organizationId:int}/workflows/states/{stateId:int}/lifecycle-stage")]
    public Task<IResult> PatchOrganizationsWorkflowsStatesLifecycleStage(int organizationId, int stateId, [FromBody] UpdateWorkflowStateLifecycleStageRequest request, CancellationToken ct, [FromServices] IWorkflowService service)
        => this.RunAsync(ctx => service.PatchOrganizationsWorkflowsStatesLifecycleStage(ctx, organizationId, stateId, request, ct));
}
