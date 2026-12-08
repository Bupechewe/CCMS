using ComplaintManagement.Application.DTOs.Responses;
using ComplaintManagement.Api.Documentation;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using ComplaintManagement.Api.Errors;
using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

using ComplaintManagement.Api.Security;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
[AllowPlatformAccount]
[AllowBeforePasswordChange]
public sealed class HealthController : ControllerBase
{
    /// <summary>Whether the service is healthy.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<HealthResponse>(200)]
    [ProducesResponseType<HealthResponse>(503)]
    [HttpGet("health")]
    public async Task<IResult> GetHealth([FromServices] HealthCheckService checks,
        [FromServices] ILogger<HealthController> logger, CancellationToken ct)
    {
        var report = await checks.CheckHealthAsync(ct);
        if (report.Status == HealthStatus.Healthy)
            return Results.Ok(new { status = "Healthy" });

        logger.LogWarning("Health check failed: {FailedChecks}.", string.Join(", ", report.Entries
            .Where(entry => entry.Value.Status != HealthStatus.Healthy)
            .Select(entry => $"{entry.Key}: {entry.Value.Description ?? "check did not complete"}")));
        // Deliberately not the error shape: the public answer is only healthy or unhealthy.
        return Results.Json(new { status = "Unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>Whether the database answers.</summary>
    /// <remarks>Access: Anyone, signed in or not.</remarks>
    [ProducesResponseType<DatabaseHealthResponse>(200)]
    [ProducesResponseType<ApiProblem>(503, "application/problem+json")]
    [HttpGet("health/database")]
    public async Task<IResult> GetHealthDatabase([FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        try
        {
            var connected = await db.Database.CanConnectAsync(ct);
            return connected
                ? Results.Ok(new { database = "Connected" })
                : new ApiError(503, title: "Database unavailable");
        }
        catch
        {
            return new ApiError(503, title: "Database connection failed",
                detail: "The database could not be reached. Check server logs for diagnostic details.");
        }
    }
}
