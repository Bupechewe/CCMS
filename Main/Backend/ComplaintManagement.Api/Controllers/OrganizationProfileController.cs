using ComplaintManagement.Application.Services.OrganizationConfiguration;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Data;
using System.Net.Mail;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationProfileController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/profile")]
    public Task<IResult> GetProfileAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationProfileService service)
        => this.RunAsync(ctx => service.GetProfileAsync(ctx, organizationId, ct));

    [HttpPut("organizations/{organizationId:int}/profile")]
    public Task<IResult> UpdateProfileAsync(int organizationId, [FromBody] ProfileRequest request, CancellationToken ct, [FromServices] IOrganizationProfileService service)
        => this.RunAsync(ctx => service.UpdateProfileAsync(ctx, organizationId, request, ct));

    [HttpGet("organizations/{organizationId:int}/priority-options")]
    public Task<IResult> GetPriorityOptionsAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationProfileService service)
        => this.RunAsync(ctx => service.GetPriorityOptionsAsync(ctx, organizationId, ct));

    [HttpPut("organizations/{organizationId:int}/priority-options")]
    public Task<IResult> UpdatePriorityOptionsAsync(int organizationId, [FromBody] PriorityOptionRequest?[] requests, CancellationToken ct, [FromServices] IOrganizationProfileService service)
        => this.RunAsync(ctx => service.UpdatePriorityOptionsAsync(ctx, organizationId, requests, ct));
}
