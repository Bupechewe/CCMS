using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.RateLimiting;
using ComplaintManagement.Application.Security;
using Microsoft.AspNetCore.RateLimiting;

namespace ComplaintManagement.Api.Setup;

/// <summary>
/// Fixed one-minute windows. The counters live in memory. The client address is the real one when trusted
/// proxies are configured, because the forwarded-headers step runs first.
/// </summary>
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

            // Sign-in is also limited per identifier, in SignInThrottle, because the identifier is in the body.
            AddPerAddressPolicy(options, "sign-in", AccountSecurityRules.SignInPerAddress);
            AddPerAddressPolicy(options, "code-requests", AccountSecurityRules.CodeRequestsPerAddress);
            AddPerAddressPolicy(options, "code-checks", AccountSecurityRules.CodeRequestsPerAddress);
            AddPerAddressPolicy(options, "refresh", AccountSecurityRules.RefreshPerAddress);

            // These run after authentication and count per signed-in account.
            AddPerUserPolicy(options, "search", AccountSecurityRules.SearchPerUser, _ => true);
            AddPerUserPolicy(options, "queue-search", AccountSecurityRules.SearchPerUser,
                context => !string.IsNullOrWhiteSpace(context.Request.Query["search"]));
            AddPerUserPolicy(options, "admin-email", AccountSecurityRules.AdminEmailsPerAdmin, _ => true);
            // Building a file costs more than reading the figures on screen.
            AddPerUserPolicy(options, "export", AccountSecurityRules.ExportsPerUser, _ => true);
        });

    private static void AddPerAddressPolicy(RateLimiterOptions options, string name, int permitsPerMinute) =>
        options.AddPolicy(name, context => Window(Address(context), permitsPerMinute));

    private static void AddPerUserPolicy(
        RateLimiterOptions options, string name, int permitsPerMinute, Func<HttpContext, bool> applies) =>
        options.AddPolicy(name, context => !applies(context)
            ? RateLimitPartition.GetNoLimiter(string.Empty)
            : Window(context.User.FindFirstValue(JwtRegisteredClaimNames.Sub) ?? Address(context), permitsPerMinute));

    private static string Address(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private static RateLimitPartition<string> Window(string key, int permitsPerMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(key, _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitsPerMinute,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            AutoReplenishment = true
        });
}
