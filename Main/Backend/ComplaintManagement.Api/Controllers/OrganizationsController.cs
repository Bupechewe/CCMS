using ComplaintManagement.Application.Services.Accounts;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationsController : ControllerBase
{
    /// <summary>Your organizations and what you may do in each.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<AccountMembership[]>(200)]
    [HttpGet("organizations")]
    public Task<IResult> GetOrganizations(CancellationToken ct, [FromServices] IOrganizationService service)
        => this.RunAsync(ctx => service.GetOrganizations(ctx, ct));

    /// <summary>One of your organizations.</summary>
    /// <remarks>Access: Any member of the organization.</remarks>
    [ProducesResponseType<OrganizationDetailResponse>(200)]
    [HttpGet("organizations/{organizationId:int}")]
    public Task<IResult> GetOrganizationsByOrganizationId(int organizationId, CancellationToken ct, [FromServices] IOrganizationService service)
        => this.RunAsync(ctx => service.GetOrganizationsByOrganizationId(ctx, organizationId, ct));

    /// <summary>Create an organization; the caller becomes its Owner.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<OrganizationCreatedResponse>(201)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations")]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostOrganizations([FromBody] CreateOrganizationRequest request, CancellationToken ct, [FromServices] IOrganizationService service)
        => this.RunAsync(ctx => service.PostOrganizations(ctx, request, ct));
}
