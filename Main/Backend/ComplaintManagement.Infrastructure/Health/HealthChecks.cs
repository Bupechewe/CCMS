using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Infrastructure.Attachments;
using ComplaintManagement.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Infrastructure.Health;

// Descriptions reach the logs only. The public endpoint reports healthy or unhealthy and nothing else.

public sealed class DatabaseHealthCheck(ComplaintDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The database cannot be reached.");
}

/// <summary>Checks that the e-mail settings exist. No message is sent and no connection is opened.</summary>
public sealed class EmailSettingsHealthCheck(IOptions<EmailOptions> options) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        var email = options.Value;
        string[] required = email.Authenticates
            ? [email.SmtpHost, email.SmtpUsername, email.SmtpPassword, email.SenderEmail, email.VerificationBaseUrl]
            : [email.SmtpHost, email.SenderEmail, email.VerificationBaseUrl];
        var present = required.All(value => !string.IsNullOrWhiteSpace(value)) && email.SmtpPort > 0;
        return Task.FromResult(present
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("E-mail settings are incomplete."));
    }
}

public sealed class AttachmentStorageHealthCheck(IAttachmentStorage storage) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        Task.FromResult(storage is not LocalAttachmentStorage local || local.CanWrite()
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The attachment storage folder is not writable."));
}

public static class HealthCheckRegistration
{
    public static IServiceCollection AddCcmsHealthChecks(this IServiceCollection services)
    {
        var timeout = TimeSpan.FromSeconds(5);
        services.AddHealthChecks()
            .AddCheck<DatabaseHealthCheck>("database", timeout: timeout)
            .AddCheck<EmailSettingsHealthCheck>("email-settings", timeout: timeout)
            .AddCheck<AttachmentStorageHealthCheck>("attachment-storage", timeout: timeout);
        return services;
    }
}
