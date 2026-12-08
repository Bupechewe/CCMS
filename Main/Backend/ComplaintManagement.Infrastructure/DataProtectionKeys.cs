using ComplaintManagement.Infrastructure.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Infrastructure;

/// <summary>Where the Data Protection keys are kept. Section "DataProtection".</summary>
public sealed class DataProtectionStoreOptions
{
    public const string Section = "DataProtection";

    /// <summary>"Folder", "Database", or empty to keep the .NET default location for the account.</summary>
    public string KeyStore { get; set; } = string.Empty;

    /// <summary>For "Folder". Relative paths start at the API content root.</summary>
    public string KeyPath { get; set; } = string.Empty;
}

public static class DataProtectionKeys
{
    private const string ApplicationName = "CCMS";

    public static IServiceCollection AddCcmsDataProtection(this IServiceCollection services)
    {
        services.AddDataProtection();

        // Resolved from DI so that configuration overrides from test hosts apply.
        services.AddOptions<KeyManagementOptions>().Configure<IServiceProvider>((options, provider) =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var store = Read(configuration);
            var loggers = provider.GetRequiredService<ILoggerFactory>();
            options.XmlRepository = Normalise(store.KeyStore) switch
            {
                "folder" => new FileSystemXmlRepository(Folder(store, provider), loggers),
                "database" => new EntityFrameworkCoreXmlRepository<ComplaintDbContext>(provider, loggers),
                "" => options.XmlRepository,
                _ => throw new InvalidOperationException("DataProtection:KeyStore must be Folder, Database or empty.")
            };
        });

        // A fixed application name lets a redeployed copy, possibly in another folder, read the same keys.
        // It is set only with a configured store, so the default behaviour is unchanged.
        services.AddOptions<DataProtectionOptions>().Configure<IConfiguration>((options, configuration) =>
        {
            if (Normalise(Read(configuration).KeyStore).Length > 0)
                options.ApplicationDiscriminator = ApplicationName;
        });

        return services;
    }

    private static DataProtectionStoreOptions Read(IConfiguration configuration) =>
        configuration.GetSection(DataProtectionStoreOptions.Section).Get<DataProtectionStoreOptions>()
        ?? new DataProtectionStoreOptions();

    private static string Normalise(string value) => value.Trim().ToLowerInvariant();

    private static DirectoryInfo Folder(DataProtectionStoreOptions store, IServiceProvider provider)
    {
        if (string.IsNullOrWhiteSpace(store.KeyPath))
            throw new InvalidOperationException("DataProtection:KeyPath is required when KeyStore is Folder.");
        var root = provider.GetRequiredService<IHostEnvironment>().ContentRootPath;
        return Directory.CreateDirectory(Path.GetFullPath(store.KeyPath, root));
    }
}
