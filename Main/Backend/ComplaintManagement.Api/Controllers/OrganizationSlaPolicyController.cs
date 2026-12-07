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
    [HttpGet("organizations/{organizationId:int}/sla-policy")]
    public Task<IResult> GetAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationSlaPolicyService service)
        => this.RunAsync(ctx => service.GetAsync(ctx, organizationId, ct));

    [HttpPut("organizations/{organizationId:int}/sla-policy")]
    public Task<IResult> UpsertAsync(int organizationId, [FromBody] UpdateSlaPolicyRequest request, CancellationToken ct, [FromServices] IOrganizationSlaPolicyService service)
        => this.RunAsync(ctx => service.UpsertAsync(ctx, organizationId, request, ct));
}
