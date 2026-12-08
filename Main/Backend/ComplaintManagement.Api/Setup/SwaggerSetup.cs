using ComplaintManagement.Api.Documentation;
using Microsoft.OpenApi;

namespace ComplaintManagement.Api.Setup;

/// <summary>API documentation, served in development only at /swagger.</summary>
internal static class SwaggerSetup
{
    internal static void AddCcmsApiDocs(this WebApplicationBuilder builder)
    {
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(options =>
        {
            // Summaries and access notes come from the controllers' XML comments.
            options.IncludeXmlComments(
                Path.Combine(AppContext.BaseDirectory, $"{typeof(SwaggerSetup).Assembly.GetName().Name}.xml"));
            options.AddSecurityDefinition(ApiDocsOperationFilter.BearerScheme, new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.Http,
                Scheme = "bearer",
                BearerFormat = "JWT",
                Description = "The accessToken returned by POST /api/auth/login."
            });
            options.OperationFilter<ApiDocsOperationFilter>();
            options.CustomSchemaIds(type => type.FullName!.Replace('+', '.'));
        });
    }

    internal static void UseCcmsApiDocs(this WebApplication app)
    {
        if (!app.Environment.IsDevelopment()) return;
        app.UseSwagger();
        app.UseSwaggerUI();
    }
}
