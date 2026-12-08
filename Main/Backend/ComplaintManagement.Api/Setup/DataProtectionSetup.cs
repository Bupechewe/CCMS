using ComplaintManagement.Infrastructure;

namespace ComplaintManagement.Api.Setup;

internal static class DataProtectionSetup
{
    internal static void AddCcmsKeyStorage(this WebApplicationBuilder builder) =>
        builder.Services.AddCcmsDataProtection();

    internal static void WarnIfKeysAreNotPersisted(this WebApplication app)
    {
        if (app.Environment.IsProduction() && string.IsNullOrWhiteSpace(app.Configuration["DataProtection:KeyStore"]))
            app.Logger.LogWarning(
                "DataProtection:KeyStore is not set. Encryption keys may not survive a redeployment.");
    }
}
