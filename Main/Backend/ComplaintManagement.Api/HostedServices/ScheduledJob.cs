namespace ComplaintManagement.Api.HostedServices;

/// <summary>Runs a job at start-up and then at each interval until the application stops.</summary>
internal static class ScheduledJob
{
    internal static async Task RunAsync(TimeSpan interval, Func<Task> run, Action<Exception> failed,
        CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);
        try
        {
            do
            {
                try
                {
                    await run();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed(ex);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The application is stopping; the next start picks up where this one left off.
        }
    }
}
