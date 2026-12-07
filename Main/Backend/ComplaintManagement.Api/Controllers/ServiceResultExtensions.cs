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
        HasAuthorizationHeader = http.Request.Headers.ContainsKey("Authorization")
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

    internal static IResult ToHttpResult(this ServiceResult result) => result.Outcome switch
    {
        ServiceOutcome.Ok => result.Value is null ? Results.Ok() : Results.Ok(result.Value),
        ServiceOutcome.Created => Results.Created(result.Location, result.Value),
        ServiceOutcome.Accepted => result.Location is null ? Results.Accepted() : Results.Accepted(result.Location, result.Value),
        ServiceOutcome.NoContent => Results.NoContent(),
        ServiceOutcome.BadRequest => result.Value is null ? Results.BadRequest() : Results.BadRequest(result.Value),
        ServiceOutcome.Unauthorized => Results.Unauthorized(),
        ServiceOutcome.Forbidden => Results.Forbid(),
        ServiceOutcome.NotFound => result.Value is null ? Results.NotFound() : Results.NotFound(result.Value),
        ServiceOutcome.Conflict => result.Value is null ? Results.Conflict() : Results.Conflict(result.Value),
        ServiceOutcome.ValidationProblem => Results.ValidationProblem(result.Errors!),
        ServiceOutcome.Problem => Results.Problem(detail: result.Detail, title: result.Title, statusCode: result.StatusCode),
        ServiceOutcome.StatusCode => Results.StatusCode(result.StatusCode!.Value),
        ServiceOutcome.Json => Results.Json(result.Value, statusCode: result.StatusCode),
        ServiceOutcome.File => Results.File(result.FileStream!, result.ContentType, result.FileName, enableRangeProcessing: false),
        _ => throw new InvalidOperationException("Unknown service outcome.")
    };
}
