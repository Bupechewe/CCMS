namespace ComplaintManagement.Api.Security;

/// <summary>
/// The refresh token's cookie: unreadable by scripts, sent only over HTTPS (browsers also accept it on
/// localhost), only on requests from this site, and only to the refresh address.
/// </summary>
internal static class SessionCookie
{
    public const string Name = "ccms_refresh";
    public const string Path = "/api/auth/refresh";

    /// <summary>A header that a form or a page on another site cannot add without being refused.</summary>
    public const string RequestHeader = "X-CCMS-Session";

    public static void Set(HttpContext http, string token, DateTime expiresAtUtc)
    {
        var options = Options(http);
        options.Expires = new DateTimeOffset(DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc));
        http.Response.Cookies.Append(Name, token, options);
    }

    public static void Clear(HttpContext http) => http.Response.Cookies.Delete(Name, Options(http));

    /// <summary>
    /// The cross-site request forgery check for the one endpoint that acts on a cookie: the custom header must
    /// be there, and whatever the browser says about where the request came from must be this site or a
    /// configured web application address.
    /// </summary>
    public static bool ComesFromTheApplication(HttpRequest request, IConfiguration configuration)
    {
        if (request.Headers[RequestHeader] != "1") return false;

        var site = request.Headers["Sec-Fetch-Site"].ToString();
        if (site is "same-origin") return true;
        if (site is "cross-site") return false;

        var origin = request.Headers.Origin.ToString();
        if (origin.Length == 0) return true;
        var allowed = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        return string.Equals(origin, $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase) ||
            allowed.Any(value => string.Equals(value.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase));
    }

    private static CookieOptions Options(HttpContext http) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = http.Request.PathBase.Add(Path),
        IsEssential = true
    };
}
