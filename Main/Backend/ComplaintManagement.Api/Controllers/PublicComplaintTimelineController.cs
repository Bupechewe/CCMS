using ComplaintManagement.Application.Services.Communication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using System.Security.Cryptography;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[AllowAnonymous]
[EnableRateLimiting("public-intake")]
public sealed class PublicComplaintTimelineController : ControllerBase
{
    [HttpGet("public/complaints/{reference}/timeline")]
    public Task<IResult> GetAsync(string reference, string? before, CancellationToken ct, [FromServices] IPublicComplaintTimelineService service)
        => this.RunAsync(ctx => service.GetAsync(ctx, reference, before, ct));
}
