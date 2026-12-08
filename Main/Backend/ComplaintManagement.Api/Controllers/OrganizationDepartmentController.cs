using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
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
    /// <summary>List departments.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ConfigurationItemResponse[]>(200)]
    [HttpGet("organizations/{organizationId:int}/departments")]
    public Task<IResult> ListAsync(int organizationId, CancellationToken ct, [FromServices] IOrganizationDepartmentService service)
        => this.RunAsync(ctx => service.ListAsync(ctx, organizationId, ct));

    /// <summary>Add a department.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ConfigurationItemResponse>(201)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/departments")]
    public Task<IResult> CreateAsync(int organizationId, [FromBody] DepartmentRequest request, CancellationToken ct, [FromServices] IOrganizationDepartmentService service)
        => this.RunAsync(ctx => service.CreateAsync(ctx, organizationId, request, ct));

    /// <summary>Change a department.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ConfigurationItemResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPut("organizations/{organizationId:int}/departments/{departmentId:int}")]
    public Task<IResult> UpdateAsync(int organizationId, int departmentId, [FromBody] DepartmentRequest request, CancellationToken ct, [FromServices] IOrganizationDepartmentService service)
        => this.RunAsync(ctx => service.UpdateAsync(ctx, organizationId, departmentId, request, ct));
}
