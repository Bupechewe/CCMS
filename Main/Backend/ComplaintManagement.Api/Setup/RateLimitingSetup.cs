using System.Threading.RateLimiting;

namespace ComplaintManagement.Api.Setup;

/// <summary>Fixed one-minute windows per client address. The counters live in memory.</summary>
internal static class RateLimitingSetup
{
    internal static void AddCcmsRateLimiting(this WebApplicationBuilder builder) =>
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            AddPerAddressPolicy(options, "auth", 20);
            AddPerAddressPolicy(options, "public-intake", 20);
            AddPerAddressPolicy(options, "attachments", 30);
            AddPerAddressPolicy(options, "client-errors", 10);
            // Opening live connections. Generous, because an office shares one address.
            AddPerAddressPolicy(options, "live", 120);
        });

    private static void AddPerAddressPolicy(
        Microsoft.AspNetCore.RateLimiting.RateLimiterOptions options, string name, int permitsPerMinute) =>
        options.AddPolicy(name, context => RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permitsPerMinute,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
}
