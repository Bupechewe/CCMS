using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using System.Text.Json;
using ComplaintManagement.Application.Services.Complaints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
public sealed class ComplaintClassificationController : ControllerBase
{
    /// <summary>Set a complaint's category and department.</summary>
    /// <remarks>Access: Owner or Administrator of the organization. Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<ClassificationResponse>(200)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPut("organizations/{organizationId:int}/complaints/{complaintId:int}/classification")]
    public Task<IResult> UpdateClassificationAsync(int organizationId, int complaintId, [FromBody] JsonElement request, CancellationToken ct, [FromServices] IComplaintClassificationService service)
        => this.RunAsync(ctx => service.UpdateClassificationAsync(ctx, organizationId, complaintId, request, ct));
}
