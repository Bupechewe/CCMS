using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Services.Accounts;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>Removes account audit records that are past their retention period.</summary>
public sealed class AccountAuditRetentionWorker(
    IServiceScopeFactory scopes, TimeProvider clock, IOptions<AccountAuditOptions> options,
    ILogger<AccountAuditRetentionWorker> logger, JobMonitor jobs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        var enabled = settings.RetentionDays > 0 && settings.CleanupIntervalHours > 0;
        jobs.Configured(JobMonitor.AccountAuditRetention, enabled);
        if (!enabled) return;

        await ScheduledJob.RunAsync(TimeSpan.FromHours(settings.CleanupIntervalHours),
            () => RunOnceAsync(stoppingToken),
            exception =>
            {
                jobs.Ran(JobMonitor.AccountAuditRetention, false);
                logger.LogError(exception, "Account audit retention failed.");
            }, stoppingToken);
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        var days = options.Value.RetentionDays;
        using var scope = scopes.CreateScope();
        var removed = await AccountAuditRetention.DeleteExpiredAsync(
            scope.ServiceProvider.GetRequiredService<IApplicationDbContext>(), clock.GetUtcNow().UtcDateTime, days, ct);
        logger.LogInformation(
            "Account audit retention removed {Count} records older than {RetentionDays} days.", removed, days);
        jobs.Ran(JobMonitor.AccountAuditRetention, true);
    }
}
