using ComplaintManagement.Api.Middleware;
using ComplaintManagement.Infrastructure.Logging;
using Serilog;

namespace ComplaintManagement.Api.Setup;

internal static class LoggingSetup
{
    internal static void AddCcmsLogging(this WebApplicationBuilder builder) =>
        // Settings are read when the host is built, so overrides supplied by test hosts apply.
        builder.Services.AddSerilog((services, logger) =>
        {
            var files = services.GetRequiredService<IConfiguration>().GetSection(LogFileOptions.Section)
                .Get<LogFileOptions>() ?? new LogFileOptions();
            SerilogConfiguration.Configure(logger, files,
                services.GetRequiredService<IHostEnvironment>().ContentRootPath);
        }, preserveStaticLogger: true);

    internal static void UseCcmsRequestLogging(this WebApplication app)
    {
        app.Use(CorrelationId.InvokeAsync);
        app.Use(RequestLogging.InvokeAsync);
    }
}
