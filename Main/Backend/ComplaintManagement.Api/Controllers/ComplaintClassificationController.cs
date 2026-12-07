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
    [HttpPut("organizations/{organizationId:int}/complaints/{complaintId:int}/classification")]
    public Task<IResult> UpdateClassificationAsync(int organizationId, int complaintId, [FromBody] JsonElement request, CancellationToken ct, [FromServices] IComplaintClassificationService service)
        => this.RunAsync(ctx => service.UpdateClassificationAsync(ctx, organizationId, complaintId, request, ct));
}
