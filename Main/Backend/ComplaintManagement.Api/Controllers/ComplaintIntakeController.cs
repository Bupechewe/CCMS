using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Application.Services.Intake;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Net.Mail;
using System.Security.Cryptography;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class ComplaintIntakeController : ControllerBase
{
    /// <summary>Which kinds of submission the organization accepts.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<SubmissionSettingsResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/complaint-submission-settings")]
    [Authorize]
    public Task<IResult> GetOrganizationsComplaintSubmissionSettings(int organizationId, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintSubmissionSettings(ctx, organizationId, ct));

    /// <summary>Change which kinds of submission are accepted.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<SubmissionSettingsResponse>(200)]
    [HttpPut("organizations/{organizationId:int}/complaint-submission-settings")]
    [Authorize]
    public Task<IResult> PutOrganizationsComplaintSubmissionSettings(int organizationId, [FromBody] UpdateComplaintSubmissionSettingsRequest request, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.PutOrganizationsComplaintSubmissionSettings(ctx, organizationId, request, ct));

    /// <summary>Submit a complaint through an organization's public portal.</summary>
    /// <remarks>Access: Anyone, in the modes the organization allows. The registered mode needs a signed-in, email-confirmed account.</remarks>
    [ProducesResponseType<PublicComplaintCreatedResponse>(201)]
    [ProducesResponseType<ApiProblem>(401, "application/problem+json")]
    [ProducesResponseType<ApiProblem>(403, "application/problem+json")]
    [AcceptsIdempotencyKey]
    [HttpPost("public/organizations/{slug}/complaints")]
    [SensitiveResponse]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> PostPublicOrganizationsComplaints(string slug, [FromBody] CreatePublicComplaintRequest request, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.PostPublicOrganizationsComplaints(ctx, slug, request, ct));

    /// <summary>Status of a complaint, by tracking credential.</summary>
    /// <remarks>Access: Anyone holding the private tracking credential.</remarks>
    [ProducesResponseType<GuestComplaintResponse>(200)]
    [HttpGet("public/complaints/{reference}/guest")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> GetPublicComplaintsGuest(string reference, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.GetPublicComplaintsGuest(ctx, reference, ct));

    /// <summary>Status of one of your own complaints.</summary>
    /// <remarks>Access: The signed-in account that submitted the complaint.</remarks>
    [ProducesResponseType<TrackedComplaintResponse>(200)]
    [HttpGet("me/complaints/{reference}")]
    [Authorize]
    public Task<IResult> GetMeComplaints(string reference, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.GetMeComplaints(ctx, reference, ct));

    /// <summary>Revoke a tracking credential.</summary>
    /// <remarks>Access: Anyone holding the private tracking credential.</remarks>
    [ProducesResponseType(204)]
    [HttpPost("public/complaints/{reference}/guest/revoke")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> PostPublicComplaintsGuestRevoke(string reference, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.PostPublicComplaintsGuestRevoke(ctx, reference, ct));
}
