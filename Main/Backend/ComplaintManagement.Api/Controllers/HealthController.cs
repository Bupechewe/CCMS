using ComplaintManagement.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

[ApiController]
[Route("api")]
public sealed class HealthController : ControllerBase
{
    [HttpGet("health")]
    public IResult GetHealth()
    {
        return Results.Ok(new
    {
        status = "Healthy",
        application = "Complaint Management System",
        timestamp = DateTime.UtcNow
    });
    }

    [HttpGet("health/database")]
    public async Task<IResult> GetHealthDatabase([FromServices] IApplicationDbContext db, CancellationToken ct)
    {
        try
        {
            var connected = await db.Database.CanConnectAsync(ct);
            return connected
                ? Results.Ok(new { database = "Connected" })
                : Results.Problem(title: "Database unavailable", statusCode: 503);
        }
        catch
        {
            return Results.Problem(title: "Database connection failed", statusCode: 503,
                detail: "The database could not be reached. Check server logs for diagnostic details.");
        }
    }
}
