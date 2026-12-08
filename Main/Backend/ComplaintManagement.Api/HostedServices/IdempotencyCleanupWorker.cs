using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Services.Idempotency;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>Deletes expired retry-safety records.</summary>
public sealed class IdempotencyCleanupWorker(
    IServiceScopeFactory scopes, IOptions<IdempotencyOptions> options,
    ILogger<IdempotencyCleanupWorker> logger, JobMonitor jobs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = options.Value.CleanupIntervalMinutes;
        jobs.Configured(JobMonitor.RetryRecordCleanup, minutes > 0);
        if (minutes <= 0)
        {
            logger.LogWarning("Retry-record cleanup is off. Expired records stay in the database.");
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Min(minutes, 24 * 60)));
        try
        {
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var deleted = await scope.ServiceProvider.GetRequiredService<IIdempotencyService>()
                        .DeleteExpiredAsync(stoppingToken);
                    logger.LogInformation("Retry-record cleanup finished: {Deleted} deleted.", deleted);
                    jobs.Ran(JobMonitor.RetryRecordCleanup, true);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    jobs.Ran(JobMonitor.RetryRecordCleanup, false);
                    logger.LogError(ex, "Retry-record cleanup failed; it will be retried.");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
