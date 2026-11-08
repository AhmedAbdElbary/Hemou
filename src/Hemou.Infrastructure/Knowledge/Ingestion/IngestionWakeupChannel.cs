using System.Threading.Channels;
using Hemou.Application.Knowledge;

namespace Hemou.Infrastructure.Knowledge.Ingestion;

public sealed class IngestionWakeupChannel : IIngestionWakeupSignal
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = false,
        SingleWriter = false
    });

    public void Signal() => _channel.Writer.TryWrite(true);

    public async Task WaitAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        delayCts.CancelAfter(timeout);

        try
        {
            await _channel.Reader.WaitToReadAsync(delayCts.Token);
            while (_channel.Reader.TryRead(out _))
            {
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Poll interval elapsed.
        }
    }
}
