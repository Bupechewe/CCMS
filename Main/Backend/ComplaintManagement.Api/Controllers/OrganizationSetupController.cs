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
    [HttpPost("organizations/{organizationId:int}/setup/complete")]
    public Task<IResult> CompleteAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationSetupService service)
        => this.RunAsync(ctx => service.CompleteAsync(ctx, organizationId, ct));
}
