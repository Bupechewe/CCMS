using ComplaintManagement.Api.Errors;

namespace ComplaintManagement.Api.Setup;

/// <summary>Controllers and the handling of failed requests.</summary>
internal static class ErrorSetup
{
    internal static void AddCcmsControllersAndErrors(this WebApplicationBuilder builder)
    {
        builder.Services.AddExceptionHandler<ApiExceptionHandler>();
        builder.Services.AddProblemDetails();
        builder.Services.AddControllers(options =>
        {
            // Request validation stays in the services; MVC only reports body and query binding failures (400).
            options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            options.ModelValidatorProviders.Clear();
        })
        .ConfigureApiBehaviorOptions(options =>
        {
            // Empty client errors are filled in by the status code pages below, in the standard shape.
            options.SuppressMapClientErrors = true;
            // Binding messages name internal types, so only the field names are passed on.
            options.InvalidModelStateResponseFactory = context => new ApiError(
                StatusCodes.Status400BadRequest,
                errors: context.ModelState.Where(entry => entry.Value is { Errors.Count: > 0 })
                    .ToDictionary(entry => entry.Key, _ => new[] { "The value is not valid." }));
        });
    }

    internal static void UseCcmsErrorHandling(this WebApplication app)
    {
        app.UseExceptionHandler();
        // Gives bodiless failures (401, 403, 404, 405, 429 and so on) the standard shape.
        app.UseStatusCodePages(context =>
            new ApiError(context.HttpContext.Response.StatusCode).ExecuteAsync(context.HttpContext));
    }
}
