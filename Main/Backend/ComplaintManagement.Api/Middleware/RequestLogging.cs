using System.Diagnostics;

namespace ComplaintManagement.Api.Middleware;

/// <summary>
/// One line per request. It records the route template, never the actual path, query, headers or body,
/// so complaint references, tokens and personal data stay out of the logs.
/// </summary>
internal static class RequestLogging
{
    internal static async Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        var started = Stopwatch.GetTimestamp();
        var failed = true;
        try
        {
            await next(http);
            failed = false;
        }
        finally
        {
            var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "(unmatched)";
            http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ComplaintManagement.Requests")
                .LogInformation("HTTP {Method} {Route} responded {StatusCode} in {ElapsedMs} ms",
                    http.Request.Method, route, failed ? 500 : http.Response.StatusCode,
                    (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
