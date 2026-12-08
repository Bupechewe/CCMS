namespace ComplaintManagement.Api.Middleware;

/// <summary>One identifier per request: on every log line, on the response header and in error bodies.</summary>
internal static class CorrelationId
{
    internal const string Header = "X-Correlation-ID";
    private static readonly object ItemKey = new();

    internal static string Get(HttpContext http)
    {
        if (http.Items.TryGetValue(ItemKey, out var value) && value is string existing) return existing;
        var incoming = http.Request.Headers[Header].ToString();
        var id = IsSafe(incoming) ? incoming : Guid.NewGuid().ToString("N");
        http.Items[ItemKey] = id;
        return id;
    }

    /// <summary>Short and limited to letters, digits, '-' and '_', so it is harmless in logs and headers.</summary>
    internal static bool IsSafe(string? value) =>
        value is { Length: >= 8 and <= 64 } && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    internal static async Task InvokeAsync(HttpContext http, RequestDelegate next)
    {
        var id = Get(http);
        // Set when the response starts, so it survives the exception handler clearing the headers.
        http.Response.OnStarting(() =>
        {
            http.Response.Headers[Header] = id;
            return Task.CompletedTask;
        });

        var logger = http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("ComplaintManagement.Requests");
        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
            await next(http);
    }
}
