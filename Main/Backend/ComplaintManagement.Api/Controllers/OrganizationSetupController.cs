using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using ComplaintManagement.Application.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationSetupController : ControllerBase
{
    /// <summary>Mark the organization's setup as finished.</summary>
    /// <remarks>Access: Owner of the organization only.</remarks>
    [ProducesResponseType<SetupCompletedResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/setup/complete")]
    public Task<IResult> CompleteAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationSetupService service)
        => this.RunAsync(ctx => service.CompleteAsync(ctx, organizationId, ct));
}
