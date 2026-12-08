using System.Globalization;
using System.Text;
using Serilog;
using Serilog.Events;

namespace ComplaintManagement.Infrastructure.Logging;

public static class SerilogConfiguration
{
    // {Exception} is deliberately absent: see ExceptionSummaryEnricher.
    private const string Template =
        "{Timestamp:yyyy-MM-ddTHH:mm:ss.fffzzz} [{Level:u3}] {CorrelationId} {SourceContext}: {Message:lj}{NewLine}{ExceptionSummary}";

    public static LoggerConfiguration Configure(LoggerConfiguration logger, LogFileOptions files, string contentRoot)
    {
        logger
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .Enrich.With<ExceptionSummaryEnricher>()
            .WriteTo.Console(outputTemplate: Template, formatProvider: CultureInfo.InvariantCulture);

        if (!string.IsNullOrWhiteSpace(files.Path))
        {
            logger.WriteTo.File(
                System.IO.Path.GetFullPath(files.Path, contentRoot),
                outputTemplate: Template,
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                fileSizeLimitBytes: Math.Max(1, files.MaxFileSizeMb) * 1024L * 1024L,
                retainedFileCountLimit: Math.Max(1, files.RetainedFileCount),
                encoding: Encoding.UTF8);
        }

        return logger;
    }
}
