using ComplaintManagement.Infrastructure.Health;

namespace ComplaintManagement.Api.Setup;

internal static class HealthSetup
{
    // Served by HealthController at GET /api/health.
    internal static void AddCcmsHealth(this WebApplicationBuilder builder) => builder.Services.AddCcmsHealthChecks();
}
