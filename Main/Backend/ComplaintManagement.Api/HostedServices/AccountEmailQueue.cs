using System.Threading.Channels;
using ComplaintManagement.Application.Interfaces;

namespace ComplaintManagement.Api.HostedServices;

/// <summary>The in-memory queue behind <see cref="IAccountEmailQueue"/>, worked one item at a time.</summary>
internal sealed class AccountEmailQueue(IServiceScopeFactory scopes, ILogger<AccountEmailQueue> logger)
    : BackgroundService, IAccountEmailQueue
{
    private const int Capacity = 1_000;

    private readonly Channel<(string? CorrelationId, Func<IServiceProvider, CancellationToken, Task> Work)> _channel =
        Channel.CreateBounded<(string?, Func<IServiceProvider, CancellationToken, Task>)>(
            new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    private int _pending;

    /// <summary>Items accepted and not yet finished.</summary>
    internal int Pending => Volatile.Read(ref _pending);

    public void Enqueue(string? correlationId, Func<IServiceProvider, CancellationToken, Task> work)
    {
        Interlocked.Increment(ref _pending);
        // A full queue refuses the newest item without making the request wait.
        if (_channel.Writer.TryWrite((correlationId, work))) return;
        Interlocked.Decrement(ref _pending);
        logger.LogWarning("An account email was not queued because the queue is full or closed.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Stopping closes the queue and lets what is already in it finish, within the host's shutdown time.
        using var closing = stoppingToken.Register(() => _channel.Writer.TryComplete());
        await foreach (var (correlationId, work) in _channel.Reader.ReadAllAsync(CancellationToken.None))
        {
            using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId ?? "none" }))
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await work(scope.ServiceProvider, CancellationToken.None);
                }
                catch (Exception error)
                {
                    // Only the kind of error: a message or stack could name a recipient or hold a code.
                    logger.LogWarning("A queued account email failed ({ErrorType}).", error.GetType().Name);
                }
                finally
                {
                    Interlocked.Decrement(ref _pending);
                }
            }
        }
    }
}
