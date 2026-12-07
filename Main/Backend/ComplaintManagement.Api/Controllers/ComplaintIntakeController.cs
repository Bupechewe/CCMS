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
    [HttpGet("organizations/{organizationId:int}/complaint-submission-settings")]
    [Authorize]
    public Task<IResult> GetOrganizationsComplaintSubmissionSettings(int organizationId, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.GetOrganizationsComplaintSubmissionSettings(ctx, organizationId, ct));

    [HttpPut("organizations/{organizationId:int}/complaint-submission-settings")]
    [Authorize]
    public Task<IResult> PutOrganizationsComplaintSubmissionSettings(int organizationId, [FromBody] UpdateComplaintSubmissionSettingsRequest request, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.PutOrganizationsComplaintSubmissionSettings(ctx, organizationId, request, ct));

    [HttpPost("public/organizations/{slug}/complaints")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> PostPublicOrganizationsComplaints(string slug, [FromBody] CreatePublicComplaintRequest request, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.PostPublicOrganizationsComplaints(ctx, slug, request, ct));

    [HttpGet("public/complaints/{reference}/guest")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> GetPublicComplaintsGuest(string reference, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.GetPublicComplaintsGuest(ctx, reference, ct));

    [HttpGet("me/complaints/{reference}")]
    [Authorize]
    public Task<IResult> GetMeComplaints(string reference, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.GetMeComplaints(ctx, reference, ct));

    [HttpPost("public/complaints/{reference}/guest/revoke")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> PostPublicComplaintsGuestRevoke(string reference, CancellationToken ct, [FromServices] IComplaintIntakeService service)
        => this.RunAsync(ctx => service.PostPublicComplaintsGuestRevoke(ctx, reference, ct));
}
