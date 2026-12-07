using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.RegularExpressions;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class OrganizationDepartmentController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/departments")]
    public Task<IResult> ListAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationDepartmentService service)
        => this.RunAsync(ctx => service.ListAsync(ctx, organizationId, ct));

    [HttpPost("organizations/{organizationId:int}/departments")]
    public Task<IResult> CreateAsync(int organizationId, [FromBody] DepartmentRequest request, CancellationToken ct, [FromServices] IOrganizationDepartmentService service)
        => this.RunAsync(ctx => service.CreateAsync(ctx, organizationId, request, ct));

    [HttpPut("organizations/{organizationId:int}/departments/{departmentId:int}")]
    public Task<IResult> UpdateAsync(int organizationId, int departmentId, [FromBody] DepartmentRequest request, CancellationToken ct, [FromServices] IOrganizationDepartmentService service)
        => this.RunAsync(ctx => service.UpdateAsync(ctx, organizationId, departmentId, request, ct));
}
