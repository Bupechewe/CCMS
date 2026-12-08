using ComplaintManagement.Api.Filters;

namespace ComplaintManagement.Api.Middleware;

/// <summary>
/// Runs after routing. The compression middleware picks an encoding from Accept-Encoding when the body is
/// first written, so removing the header here leaves a marked endpoint's response uncompressed.
/// </summary>
internal static class CompressionExclusion
{
    internal static Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        if (http.GetEndpoint()?.Metadata.GetMetadata<SensitiveResponseAttribute>() is not null)
            http.Request.Headers.AcceptEncoding = default;
        return next(http);
    }
}
