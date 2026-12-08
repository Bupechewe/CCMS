using ComplaintManagement.Api.LiveUpdates;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>
/// "LiveUpdates:SessionCheckSeconds" (default 15). The check cannot be turned off: without it, an expired
/// session could keep listening, so a missing or non-positive value uses the default.
/// </summary>
internal sealed class LiveSessionCheckWorker(
    LiveConnectionGuard guard, IConfiguration configuration, ILogger<LiveSessionCheckWorker> logger) : BackgroundService
{
    private const int DefaultSeconds = 15;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configured = configuration.GetValue("LiveUpdates:SessionCheckSeconds", DefaultSeconds);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(configured > 0 ? configured : DefaultSeconds));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await guard.CheckAsync(null, stoppingToken);
                }
                catch (Exception error)
                {
                    if (stoppingToken.IsCancellationRequested) return;
                    logger.LogWarning("Live connection check failed ({ErrorType}); will retry.", error.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
