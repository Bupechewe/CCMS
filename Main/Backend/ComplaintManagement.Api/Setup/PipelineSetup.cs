using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Api.Security;

namespace ComplaintManagement.Api.Setup;

internal static class PipelineSetup
{
    // Request pipeline. The order matters:
    //   1. Exception handler and status code pages: every failure leaves in the standard error shape,
    //      without exposing internals.
    //   2. Trusted proxy headers (only when proxies are configured): later steps see the real client address.
    //   3. Correlation id and the one-line request log, so every later log line carries the id.
    //   4. HSTS (production), HTTPS redirection, security headers and response compression.
    //   5. Routing: must run before the compression exclusion, CORS, authentication and the boundary check.
    //   6. CORS: only the configured frontend origins.
    //   7. Authentication, rate limiting, then the account restrictions (platform accounts reach only the
    //      endpoints marked for them; an unchanged first password allows only changing it), then authorization.
    //   8. Suspended organizations: members are told why their organization is closed to them. Then the
    //      complaint boundary: blocks a submitter from working a complaint they raised, and blocks changes
    //      to anonymous complaints whose content has been purged. It reads the route values from step 5.
    //   9. Controllers and the live-update hub.
    internal static void UseCcmsPipeline(this WebApplication app)
    {
        app.UseCcmsApiDocs();
        app.UseCcmsErrorHandling();
        app.UseCcmsProxyHeaders();
        app.UseCcmsRequestLogging();
        app.UseCcmsTransportProtection();
        app.UseRouting();
        app.Use(CompressionExclusion.InvokeAsync);
        app.UseCors(SecuritySetup.CorsPolicy);
        app.UseAuthentication();
        app.UseRateLimiter();
        app.Use(AccountRestrictions.InvokeAsync);
        app.UseAuthorization();
        app.Use(SuspendedOrganizationBoundary.InvokeAsync);
        app.Use(OrganizationComplaintBoundary.InvokeAsync);
        app.MapControllers();
        app.MapCcmsLiveUpdates();
    }
}
