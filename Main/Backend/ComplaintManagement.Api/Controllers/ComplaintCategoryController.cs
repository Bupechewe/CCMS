using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Application.Services.Complaints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Text.RegularExpressions;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintCategoryController : ControllerBase
{
    /// <summary>List complaint categories.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ConfigurationItemResponse[]>(200)]
    [HttpGet("organizations/{organizationId:int}/categories")]
    public Task<IResult> ListAsync(int organizationId, CancellationToken ct, [FromServices] IComplaintCategoryService service)
        => this.RunAsync(ctx => service.ListAsync(ctx, organizationId, ct));

    /// <summary>Add a complaint category.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ConfigurationItemResponse>(201)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/categories")]
    public Task<IResult> CreateAsync(int organizationId, [FromBody] CategoryRequest request, CancellationToken ct, [FromServices] IComplaintCategoryService service)
        => this.RunAsync(ctx => service.CreateAsync(ctx, organizationId, request, ct));

    /// <summary>Change a complaint category.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<ConfigurationItemResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPut("organizations/{organizationId:int}/categories/{categoryId:int}")]
    public Task<IResult> UpdateAsync(int organizationId, int categoryId, [FromBody] CategoryRequest request, CancellationToken ct, [FromServices] IComplaintCategoryService service)
        => this.RunAsync(ctx => service.UpdateAsync(ctx, organizationId, categoryId, request, ct));
}
