using ComplaintManagement.Api.Errors;
using ComplaintManagement.Api.Security;
using ComplaintManagement.Application.Common;
using ComplaintManagement.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace ComplaintManagement.Api.Controllers;

/// <summary>Connects controllers to the application services: builds the request context and maps results to HTTP.</summary>
internal static class ServiceResultExtensions
{
    internal static RequestContext ToRequestContext(this HttpContext http) => new()
    {
        User = http.User,
        AccountUser = http.Items.TryGetValue(typeof(AccountSession), out var account) ? account as User : null,
        GuestAccessToken = http.Request.Headers["X-Guest-Access-Token"].ToString(),
        HasAuthorizationHeader = http.Request.Headers.ContainsKey("Authorization"),
        IdempotencyKey = http.Request.Headers.TryGetValue("Idempotency-Key", out var key) ? key.ToString() : null,
        IpAddress = http.Connection.RemoteIpAddress?.ToString(),
        CorrelationId = Middleware.CorrelationId.Get(http)
    };

    /// <summary>Runs a service call, copies the response headers it asked for, and maps its result.</summary>
    internal static async Task<IResult> RunAsync(this ControllerBase controller,
        Func<RequestContext, Task<ServiceResult>> call)
    {
        var context = controller.HttpContext.ToRequestContext();
        var result = await call(context);
        foreach (var (name, value) in context.ResponseHeaders)
            controller.HttpContext.Response.Headers[name] = value;
        return result.ToHttpResult();
    }

    // Bodiless failures are left empty here; the status code pages give them the standard error shape.
    internal static IResult ToHttpResult(this ServiceResult result) => result.Outcome switch
    {
        ServiceOutcome.Ok => result.Value is null ? Results.Ok() : Results.Ok(result.Value),
        ServiceOutcome.Created => Results.Created(result.Location, result.Value),
        ServiceOutcome.Accepted => result.Location is null ? Results.Accepted() : Results.Accepted(result.Location, result.Value),
        ServiceOutcome.NoContent => Results.NoContent(),
        ServiceOutcome.BadRequest => result.Value is null ? Results.BadRequest() : Error(400, result.Value),
        ServiceOutcome.Unauthorized => Results.Unauthorized(),
        ServiceOutcome.Forbidden => Results.Forbid(),
        ServiceOutcome.NotFound => result.Value is null ? Results.NotFound() : Error(404, result.Value),
        ServiceOutcome.Conflict => result.Value is null ? Results.Conflict() : Error(409, result.Value),
        ServiceOutcome.ValidationProblem => new ApiError(400, errors: result.Errors),
        ServiceOutcome.Problem => new ApiError(result.StatusCode ?? 500, title: result.Title, detail: result.Detail),
        ServiceOutcome.StatusCode => Results.StatusCode(result.StatusCode!.Value),
        ServiceOutcome.Json => result.StatusCode >= 400
            ? Error(result.StatusCode.Value, result.Value)
            : Results.Json(result.Value, statusCode: result.StatusCode),
        ServiceOutcome.File => Results.File(result.FileStream!, result.ContentType, result.FileName, enableRangeProcessing: false),
        _ => throw new InvalidOperationException("Unknown service outcome.")
    };

    private static ApiError Error(int status, object? body) => new(status, body: body);
}
