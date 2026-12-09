namespace ComplaintManagement.Api.Middleware;

internal static class SecurityHeaders
{
    // API responses are data. Nothing in them should ever run or be framed.
    internal const string ApiPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    // The Swagger page loads its own scripts and styles, plus a small inline style block and data: icons.
    internal const string DocsPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; " +
        "connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    // For the built web application, should this host serve it (see docs/HOSTING-SETTINGS.md).
    // The same policy, without frame-ancestors, is written into the built index.html.
    internal const string WebPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; " +
        "font-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; " +
        "form-action 'self'";

    internal static Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        // Set when the response starts, so error handling that clears headers does not drop them.
        http.Response.OnStarting(() =>
        {
            var headers = http.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=()";
            headers.ContentSecurityPolicy = PolicyFor(http.Request.Path);
            // Answers can hold complaint contents and personal details, so nothing may keep a copy.
            if (http.Request.Path.StartsWithSegments("/api") && headers.CacheControl.Count == 0)
                headers.CacheControl = "private, no-store";
            return Task.CompletedTask;
        });
        return next(http);
    }

    private static string PolicyFor(PathString path) =>
        path.StartsWithSegments("/api") ? ApiPolicy
        : path.StartsWithSegments("/swagger") ? DocsPolicy
        : WebPolicy;
}
