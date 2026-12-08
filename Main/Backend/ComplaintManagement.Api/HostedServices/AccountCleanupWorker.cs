using ComplaintManagement.Application.Common;
using ComplaintManagement.Application.Configuration;
using ComplaintManagement.Application.Interfaces;
using ComplaintManagement.Application.Services.Accounts;
using Microsoft.Extensions.Options;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>Removes expired sign-in sessions and emailed codes.</summary>
public sealed class AccountCleanupWorker(
    IServiceScopeFactory scopes, TimeProvider clock, IOptions<SignInSessionOptions> options,
    ILogger<AccountCleanupWorker> logger, JobMonitor jobs) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = options.Value.CleanupIntervalMinutes;
        jobs.Configured(JobMonitor.AccountCleanup, minutes > 0);
        if (minutes <= 0) return;

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        do
        {
            try
            {
                logger.LogInformation("Account cleanup started.");
                using var scope = scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                var (sessions, codes) = await AccountCleanup.DeleteExpiredAsync(
                    db, clock.GetUtcNow().UtcDateTime, stoppingToken);
                logger.LogInformation(
                    "Account cleanup removed {SessionCount} session records and {CodeCount} codes.", sessions, codes);
                jobs.Ran(JobMonitor.AccountCleanup, true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                jobs.Ran(JobMonitor.AccountCleanup, false);
                logger.LogError(ex, "Account cleanup failed.");
            }
        }
        while (await WaitAsync(timer, stoppingToken));
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
