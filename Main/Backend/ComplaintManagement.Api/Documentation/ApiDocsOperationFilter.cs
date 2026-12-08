using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace ComplaintManagement.Api.Documentation;

/// <summary>
/// Adds what can be read from the endpoint itself: whether it needs a sign-in, the special headers it
/// takes, and the error responses that follow from those. Roles are described in each action's remarks.
/// </summary>
internal sealed class ApiDocsOperationFilter : IOperationFilter
{
    internal const string BearerScheme = "Bearer";

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var metadata = context.ApiDescription.ActionDescriptor.EndpointMetadata;
        var path = context.ApiDescription.RelativePath ?? string.Empty;
        var needsSignIn = metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any();

        if (needsSignIn)
        {
            operation.Security =
                [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference(BearerScheme, context.Document)] = [] }];
            Error("401", "Not signed in, or the session has ended.");
            Error("403", "Signed in, but not allowed.");
        }

        if (path.StartsWith("api/public/complaints/{reference}", StringComparison.OrdinalIgnoreCase))
            Header("X-Guest-Access-Token", "The private tracking credential, for people who are not signed in.");

        if (metadata.OfType<AcceptsIdempotencyKeyAttribute>().Any())
        {
            Header("Idempotency-Key",
                "16 to 100 letters, digits, hyphens or underscores. Repeat the same key to retry safely.");
            Error("409", "The key was used for different content, or the request conflicts with the current state.");
        }

        if (operation.Parameters?.Count > 0 || operation.RequestBody is not null)
            Error("400", "The request is not valid.");
        if (path.Contains('{'))
            Error("404", "Not found, or not visible to this caller.");
        if (metadata.OfType<EnableRateLimitingAttribute>().Any())
            Error("429", "Too many requests.");
        Error("500", "Unexpected error. Quote errorReference when reporting it.");

        void Header(string name, string description)
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = name,
                In = ParameterLocation.Header,
                Required = false,
                Description = description,
                Schema = new OpenApiSchema { Type = JsonSchemaType.String }
            });
        }

        void Error(string status, string description)
        {
            operation.Responses ??= new OpenApiResponses();
            if (operation.Responses.ContainsKey(status)) return;
            operation.Responses[status] = new OpenApiResponse
            {
                Description = description,
                Content = new Dictionary<string, IOpenApiMediaType>
                {
                    ["application/problem+json"] = new OpenApiMediaType
                    {
                        Schema = context.SchemaGenerator.GenerateSchema(typeof(ApiProblem), context.SchemaRepository)
                    }
                }
            };
        }
    }
}
