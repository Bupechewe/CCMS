using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Application.Exceptions;
using Microsoft.AspNetCore.Diagnostics;

namespace ComplaintManagement.Api.Errors;

/// <summary>Maps exceptions to the standard error response. Internals never reach the caller.</summary>
internal sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = CorrelationId.Get(http) });
        ApiError error;
        switch (exception)
        {
            case RequestValidationException validation:
                error = new ApiError(validation.StatusCode, validation.Code, validation.Message, validation.Errors);
                break;
            case AppException expected:
                logger.LogInformation("Request refused with {ErrorCode}.", expected.Code);
                error = new ApiError(expected.StatusCode, expected.Code, expected.Message);
                break;
            case BadHttpRequestException bad:
                error = new ApiError(bad.StatusCode);
                break;
            default:
                logger.LogError(exception, "Unhandled error while processing a request.");
                error = new ApiError(StatusCodes.Status500InternalServerError);
                break;
        }

        await error.ExecuteAsync(http);
        return true;
    }
}
