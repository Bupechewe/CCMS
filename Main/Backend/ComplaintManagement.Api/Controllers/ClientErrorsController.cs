using ComplaintManagement.Api.Documentation;
using ComplaintManagement.Api.Errors;
using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Application.Common.Helpers;
using ComplaintManagement.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

using ComplaintManagement.Api.Security;

namespace ComplaintManagement.Api.Controllers;

/// <summary>Receives errors from the web application. Nothing is stored beyond the log.</summary>
[ApiController]
[Route("api")]
[AllowAnonymous]
[AllowPlatformAccount]
[AllowBeforePasswordChange]
[EnableRateLimiting("client-errors")]
public sealed class ClientErrorsController : ControllerBase
{
    internal const int MaximumBodyBytes = 4096;

    /// <summary>Report an error from the web application. Only a log entry is kept.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType(204)]
    [ProducesResponseType<ApiProblem>(413, "application/problem+json")]
    [HttpPost("client-errors")]
    [RequestSizeLimit(MaximumBodyBytes)]
    public IResult Report([FromBody] ClientErrorReport report, [FromServices] ILogger<ClientErrorsController> logger)
    {
        if (Request.ContentLength > MaximumBodyBytes)
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        var message = LogScrubber.Scrub(report.Message, 500);
        if (message.Length == 0)
            return new ApiError(400, message: "An error message is required.");

        logger.LogWarning("Frontend error on {ClientRoute} (build {ClientBuild}, reference {ClientReference}): {ClientMessage}",
            LogScrubber.Scrub(report.Route, 200), LogScrubber.Scrub(report.Build, 64),
            CorrelationId.IsSafe(report.CorrelationId) ? report.CorrelationId : "none", message);
        return Results.NoContent();
    }
}
