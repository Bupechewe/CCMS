using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Filters;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.DTOs;
using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Application.Services.Legal;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[Authorize]
[NoStoreResponse]
[AllowPlatformAccount]
[AllowBeforeTermsAcceptance]
public sealed class TermsController : ControllerBase
{
    /// <summary>The terms this account still has to accept.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType<LegalDocumentResponse[]>(200)]
    [HttpGet("me/terms")]
    public async Task<IResult> GetPendingAsync([FromServices] ITermsService terms, [FromServices] TimeProvider clock, CancellationToken ct) =>
        Results.Ok(await terms.PendingAsync(AccountSession.GetUser(HttpContext).Id,
            TermsRequirement.SignedInAt(User) ?? clock.GetUtcNow().UtcDateTime, ct));

    /// <summary>Accept the terms that were shown.</summary>
    /// <remarks>Access: Any signed-in account.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(409, "application/problem+json")]
    [HttpPost("me/terms/accept")]
    public Task<IResult> AcceptAsync([FromBody] AcceptTermsRequest request, [FromServices] ITermsService terms, CancellationToken ct) =>
        this.RunAsync(_ => terms.AcceptAsync(AccountSession.GetUser(HttpContext).Id, request.VersionKeys, ct));
}
