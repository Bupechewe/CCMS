using System.Text.Json;
using System.Text.Json.Nodes;
using ComplaintManagement.Api.Middleware;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Errors;

/// <summary>
/// The one shape every error response has (problem details):
/// type, title, status, code, message, errors (field errors, when there are any) and errorReference.
/// </summary>
internal sealed class ApiError(
    int statusCode,
    string? code = null,
    string? message = null,
    IDictionary<string, string[]>? errors = null,
    string? title = null,
    string? detail = null,
    object? body = null) : IResult, IActionResult
{
    internal const string ContentType = "application/problem+json";

    public Task ExecuteResultAsync(ActionContext context) => ExecuteAsync(context.HttpContext);

    public Task ExecuteAsync(HttpContext http)
    {
        // Values a service already put in its error body are kept as they are.
        var document = body is null
            ? new JsonObject()
            : JsonSerializer.SerializeToNode(body, JsonSerializerOptions.Web) as JsonObject ?? new JsonObject();
        if (errors is not null)
            document["errors"] = JsonSerializer.SerializeToNode(errors, JsonSerializerOptions.Web);

        var hasFieldErrors = document["errors"] is JsonObject { Count: > 0 };
        var defaults = Defaults(statusCode);
        document["type"] ??= $"https://httpstatuses.io/{statusCode}";
        document["title"] ??= title ?? defaults.Title;
        document["status"] = statusCode;
        document["code"] ??= code ?? (statusCode == 400 && hasFieldErrors ? "validation_failed" : defaults.Code);
        document["message"] ??= message ?? detail ?? title ??
            (hasFieldErrors ? "Check your entries and try again." : defaults.Message);
        if (detail is not null) document["detail"] = detail;
        document["errorReference"] = CorrelationId.Get(http);

        http.Response.StatusCode = statusCode;
        return http.Response.WriteAsJsonAsync(document, options: null, contentType: ContentType);
    }

    private static (string Title, string Code, string Message) Defaults(int status) => status switch
    {
        400 => ("Bad Request", "bad_request", "The request could not be understood. Check your entries and try again."),
        401 => ("Unauthorized", "not_authenticated", "Sign in to continue."),
        403 => ("Forbidden", "forbidden", "You do not have permission to perform this action."),
        404 => ("Not Found", "not_found", "That item was not found."),
        405 => ("Method Not Allowed", "method_not_allowed", "That action is not supported here."),
        409 => ("Conflict", "conflict", "This operation conflicts with the current state. Reload and try again."),
        410 => ("Gone", "gone", "That file is no longer available."),
        413 => ("Content Too Large", "payload_too_large", "The request is too large."),
        415 => ("Unsupported Media Type", "unsupported_media_type", "That content type is not supported."),
        423 => ("Locked", "account_locked", "This account is temporarily locked. Try again later."),
        429 => ("Too Many Requests", "rate_limited", "Too many requests. Please try again later."),
        503 => ("Service Unavailable", "service_unavailable", "The service is temporarily unavailable. Try again shortly."),
        >= 500 => ("Server Error", "server_error", "Something went wrong on our side. Try again shortly."),
        _ => ("Error", "error", "The request could not be completed.")
    };
}
