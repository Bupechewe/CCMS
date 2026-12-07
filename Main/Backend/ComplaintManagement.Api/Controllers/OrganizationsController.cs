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
    [HttpGet("organizations")]
    public Task<IResult> GetOrganizations(CancellationToken ct, [FromServices] IOrganizationService service)
        => this.RunAsync(ctx => service.GetOrganizations(ctx, ct));

    [HttpGet("organizations/{organizationId:int}")]
    public Task<IResult> GetOrganizationsByOrganizationId(int organizationId, CancellationToken ct, [FromServices] IOrganizationService service)
        => this.RunAsync(ctx => service.GetOrganizationsByOrganizationId(ctx, organizationId, ct));

    [HttpPost("organizations")]
    [EnableRateLimiting("auth")]
    public Task<IResult> PostOrganizations([FromBody] CreateOrganizationRequest request, CancellationToken ct, [FromServices] IOrganizationService service)
        => this.RunAsync(ctx => service.PostOrganizations(ctx, request, ct));
}
