using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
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
    /// <summary>List a complaint's messages and, for staff, internal notes.</summary>
    /// <remarks>Access: Owner or Administrator (every complaint); ComplaintHandler (assigned complaints only). Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<ComplaintMessageResponse[]>(200)]
    [HttpGet("organizations/{organizationId:int}/complaints/{complaintId:int}/messages")]
    [Authorize]
    public Task<IResult> GetOrganizationsComplaintsMessages(int organizationId, int complaintId, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintsMessages(ctx, organizationId, complaintId, ct));

    /// <summary>Send a reply or add an internal note.</summary>
    /// <remarks>Access: Owner or Administrator; ComplaintHandler on assigned complaints. Never the person who submitted the complaint.</remarks>
    [ProducesResponseType<ComplaintMessageResponse>(201)]
    [AcceptsIdempotencyKey]
    [HttpPost("organizations/{organizationId:int}/complaints/{complaintId:int}/messages")]
    [Authorize]
    public Task<IResult> PostOrganizationsComplaintsMessages(int organizationId, int complaintId, [FromBody] CreateComplaintMessageRequest request, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.PostOrganizationsComplaintsMessages(ctx, organizationId, complaintId, request, ct));

    /// <summary>List the messages visible to the person who complained.</summary>
    /// <remarks>Access: The signed-in account that submitted the complaint, or anyone holding its private tracking credential.</remarks>
    [ProducesResponseType<ComplaintMessageResponse[]>(200)]
    [HttpGet("public/complaints/{reference}/messages")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> GetPublicComplaintsMessages(string reference, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.GetPublicComplaintsMessages(ctx, reference, ct));

    /// <summary>Reply as the person who complained.</summary>
    /// <remarks>Access: The signed-in account that submitted the complaint, or anyone holding its private tracking credential.</remarks>
    [ProducesResponseType<ComplaintMessageResponse>(201)]
    [AcceptsIdempotencyKey]
    [HttpPost("public/complaints/{reference}/messages")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> PostPublicComplaintsMessages(string reference, [FromBody] CreateComplaintMessageRequest request, CancellationToken ct, [FromServices] IComplaintCommunicationService service)
        => this.RunAsync(ctx => service.PostPublicComplaintsMessages(ctx, reference, request, ct));
}
