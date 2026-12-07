using ComplaintManagement.Application.Services.Communication;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ComplaintCommunicationController : ControllerBase
{
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/messages")]
    [Authorize]
    public Task<IResult> GetOrganizationsComplaintsMessages(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsMessages(ctx, organizationId, complaintId, ct));

    [HttpPost("organizations/{organizationId:int}/complaints/{complaintId:int}/messages")]
    [Authorize]
    public Task<IResult> PostOrganizationsComplaintsMessages(int organizationId, int complaintId, [FromBody] CreateComplaintMessageRequest request, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.PostOrganizationsComplaintsMessages(ctx, organizationId, complaintId, request, ct));

    [HttpGet("public/complaints/{reference}/messages")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> GetPublicComplaintsMessages(string reference, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.GetPublicComplaintsMessages(ctx, reference, ct));

    [HttpPost("public/complaints/{reference}/messages")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> PostPublicComplaintsMessages(string reference, [FromBody] CreateComplaintMessageRequest request, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.PostPublicComplaintsMessages(ctx, reference, request, ct));
}
