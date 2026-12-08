using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Legal;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class LegalController : ControllerBase
{
    /// <summary>The platform's draft privacy or terms text.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<LegalDocumentResponse>(200)]
    [HttpGet("public/legal/{kind}")]
    [AllowAnonymous]
    [AllowPlatformAccount]
    public Task<IResult> GetPlatformAsync(string kind, CancellationToken ct, [FromServices] ILegalService service)
        => this.RunAsync(_ => service.GetPlatformAsync(kind, ct));

    /// <summary>The privacy or terms text that applies to an organization.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<LegalDocumentResponse>(200)]
    [HttpGet("public/organizations/{slug}/legal/{kind}")]
    [AllowAnonymous]
    [EnableRateLimiting("public-intake")]
    public Task<IResult> GetForOrganizationAsync(string slug, string kind, CancellationToken ct, [FromServices] ILegalService service)
        => this.RunAsync(_ => service.GetForOrganizationAsync(slug, kind, ct));

    /// <summary>An organization's current wording and its published versions.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<LegalSettingsResponse>(200)]
    [HttpGet("organizations/{organizationId:int}/legal")]
    [Authorize]
    public Task<IResult> GetSettingsAsync(int organizationId, CancellationToken ct, [FromServices] ILegalService service)
        => this.RunAsync(ctx => service.GetSettingsAsync(ctx, organizationId, ct));

    /// <summary>Publish and confirm a new version of the organization's privacy or terms text.</summary>
    /// <remarks>Access: Owner or Administrator of the organization.</remarks>
    [ProducesResponseType<LegalDocumentResponse>(201)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("organizations/{organizationId:int}/legal/{kind}")]
    [Authorize]
    public Task<IResult> PublishAsync(int organizationId, string kind, [FromBody] PublishLegalTextRequest request,
        CancellationToken ct, [FromServices] ILegalService service)
        => this.RunAsync(ctx => service.PublishAsync(ctx, organizationId, kind, request, ct));
}
