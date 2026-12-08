using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Services.Accounts;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>Anonymizes accounts whose deletion grace period is over.</summary>
public sealed class AccountDeletionWorker(
    IServiceScopeFactory scopes, IOptions<AccountDeletionOptions> options,
    ILogger<AccountDeletionWorker> logger, JobMonitor jobs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = options.Value.IntervalHours;
        jobs.Configured(JobMonitor.AccountDeletion, hours > 0);
        if (hours <= 0) return;

        await ScheduledJob.RunAsync(TimeSpan.FromHours(hours), async () =>
        {
            logger.LogInformation("Account deletion started.");
            using var scope = scopes.CreateScope();
            var run = await scope.ServiceProvider.GetRequiredService<IAccountDeletionService>()
                .AnonymizeDueAsync(stoppingToken);
            logger.LogInformation(
                "Account deletion finished: {AnonymizedCount} anonymized, {SkippedCount} on hold, {FailedCount} failed.",
                run.Anonymized, run.Skipped, run.Failed);
            jobs.Ran(JobMonitor.AccountDeletion, run.Failed == 0);
        }, exception =>
        {
            jobs.Ran(JobMonitor.AccountDeletion, false);
            logger.LogError(exception, "Account deletion failed.");
        }, stoppingToken);
    }
}
