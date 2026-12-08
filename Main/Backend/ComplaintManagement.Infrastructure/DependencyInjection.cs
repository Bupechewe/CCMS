using Microsoft.Extensions.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Services.Reporting;
using ComplaintManagement.Infrastructure.Reporting;
using QuestPDF.Infrastructure;
using ComplaintManagement.Infrastructure.Attachments;
using ComplaintManagement.Infrastructure.Data;
using ComplaintManagement.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ComplaintManagement.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers the database, e-mail delivery and private attachment storage.
    /// Option binding (EmailOptions, AttachmentStorageOptions) stays in the API host.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<ComplaintDbContext>((provider, options) => options.UseSqlServer(connectionString,
            sql => sql.CommandTimeout(CommandTimeoutSeconds(provider.GetRequiredService<IConfiguration>()))));
        services.AddScoped<IApplicationDbContext>(provider => provider.GetRequiredService<ComplaintDbContext>());
        services.AddTransient<IEmailService, MailKitEmailService>();
        services.AddSingleton<IAttachmentStorage, LocalAttachmentStorage>();
        AddReportWriters(services);
        return services;
    }

    private static void AddReportWriters(IServiceCollection services)
    {
        // QuestPDF Community licence. Whoever runs this system must qualify for it; see docs/EXPORT-LICENCES.md.
        QuestPDF.Settings.License = LicenseType.Community;
        // A character the bundled font lacks shows as a blank instead of failing the whole export.
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false;
        services.AddSingleton<IReportWriter, XlsxReportWriter>();
        services.AddSingleton<IReportWriter, PdfReportWriter>();
    }

    public const int DefaultCommandTimeoutSeconds = 30;

    /// <summary>"Database:CommandTimeoutSeconds". Missing or not positive keeps the default.</summary>
    private static int CommandTimeoutSeconds(IConfiguration configuration) =>
        configuration.GetValue<int?>("Database:CommandTimeoutSeconds") is > 0 and var seconds
            ? seconds : DefaultCommandTimeoutSeconds;
}
