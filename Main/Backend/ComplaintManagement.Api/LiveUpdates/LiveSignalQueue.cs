using System.Threading.Channels;
using ComplaintManagement.Application.Interfaces;

namespace ComplaintManagement.Api.LiveUpdates;

/// <summary>
/// Holds signals until the dispatcher sends them, so a request never waits for a browser. A full queue
/// drops the oldest: signals are hints, and clients also refetch on their own.
/// </summary>
internal sealed class LiveSignalQueue : ILiveSignals
{
    private readonly Channel<LiveSignalBatch> _channel = Channel.CreateBounded<LiveSignalBatch>(
        new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    public ChannelReader<LiveSignalBatch> Reader => _channel.Reader;

    public void Publish(LiveSignalBatch batch) => _channel.Writer.TryWrite(batch);
}
