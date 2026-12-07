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
    [HttpGet("public/organizations/{slug}/submission-options")]
    public Task<IResult> GetPublicOrganizationsSubmissionOptions(string slug, CancellationToken ct, [FromServices] IPublicComplaintConfigurationService service)
        => this.RunAsync(ctx => service.GetPublicOrganizationsSubmissionOptions(ctx, slug, ct));

    [HttpGet("public/organizations/{slug}/categories")]
    public Task<IResult> GetCategoriesAsync(string slug, int? page, int? pageSize, CancellationToken ct, [FromServices] IPublicComplaintConfigurationService service)
        => this.RunAsync(ctx => service.GetCategoriesAsync(ctx, slug, page, pageSize, ct));

    [HttpGet("public/organizations/{slug}/departments")]
    public Task<IResult> GetDepartmentsAsync(string slug, int? page, int? pageSize, CancellationToken ct, [FromServices] IPublicComplaintConfigurationService service)
        => this.RunAsync(ctx => service.GetDepartmentsAsync(ctx, slug, page, pageSize, ct));
}
