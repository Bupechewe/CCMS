using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.OrganizationConfiguration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[AllowAnonymous]
[EnableRateLimiting("public-intake")]
public sealed class PublicComplaintConfigurationController : ControllerBase
{
    /// <summary>What an organization's public portal accepts.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<SubmissionOptionsResponse>(200)]
    [HttpGet("public/organizations/{slug}/submission-options")]
    public Task<IResult> GetPublicOrganizationsSubmissionOptions(string slug, CancellationToken ct, [FromServices] IPublicComplaintConfigurationService service)
        => this.RunAsync(ctx => service.GetPublicOrganizationsSubmissionOptions(ctx, slug, ct));

    /// <summary>Active categories for the public form.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<PublicChoicePage>(200)]
    [HttpGet("public/organizations/{slug}/categories")]
    public Task<IResult> GetCategoriesAsync(string slug, int? page, int? pageSize, CancellationToken ct, [FromServices] IPublicComplaintConfigurationService service)
        => this.RunAsync(ctx => service.GetCategoriesAsync(ctx, slug, page, pageSize, ct));

    /// <summary>Active departments for the public form.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<PublicChoicePage>(200)]
    [HttpGet("public/organizations/{slug}/departments")]
    public Task<IResult> GetDepartmentsAsync(string slug, int? page, int? pageSize, CancellationToken ct, [FromServices] IPublicComplaintConfigurationService service)
        => this.RunAsync(ctx => service.GetDepartmentsAsync(ctx, slug, page, pageSize, ct));
}
