using ComplaintManagement.Application.Services.Platform;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>Checks once at start-up that there is a platform administrator. It never stops the application.</summary>
public sealed class PlatformAdminStartup(IServiceScopeFactory scopes, ILogger<PlatformAdminStartup> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<PlatformAdminBootstrapper>().RunAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // For example a database that has not been upgraded yet.
            logger.LogWarning(ex, "The platform administrator check could not run.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
