using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationSlaPolicyController : ControllerBase
{
    /// <summary>The service deadline policy.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<SlaPolicyResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/sla-policy")]
    public Task<IResult> GetAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationSlaPolicyService service)
        => this.RunAsync(ctx => service.GetAsync(ctx, organizationId, ct));

    /// <summary>Create or change the service deadline policy.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<SlaPolicyResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPut("organizations/{organizationId:int}/sla-policy")]
    public Task<IResult> UpsertAsync(int organizationId, [FromBody] UpdateSlaPolicyRequest request, CancellationToken ct, [FromServices] IOrganizationSlaPolicyService service)
        => this.RunAsync(ctx => service.UpsertAsync(ctx, organizationId, request, ct));
}
