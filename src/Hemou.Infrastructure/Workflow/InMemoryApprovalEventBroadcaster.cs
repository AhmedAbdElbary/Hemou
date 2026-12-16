using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Hemou.Application.Workflow;

namespace Hemou.Infrastructure.Workflow;

public sealed class InMemoryApprovalEventBroadcaster : IApprovalEventBroadcaster
{
    private const int MaxReplayEvents = 256;
    private readonly object _gate = new();
    private readonly LinkedList<ApprovalStatusChangedEvent> _replayBuffer = [];
    private readonly Dictionary<Guid, Channel<ApprovalStatusChangedEvent>> _subscribers = [];

    public void Publish(ApprovalStatusChangedEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        List<Channel<ApprovalStatusChangedEvent>> targets;
        lock (_gate)
        {
            foreach (var existing in _replayBuffer)
            {
                if (string.Equals(existing.EventId, evt.EventId, StringComparison.Ordinal))
                    return;
            }

            _replayBuffer.AddLast(evt);
            while (_replayBuffer.Count > MaxReplayEvents)
                _replayBuffer.RemoveFirst();

            targets = _subscribers.Values.ToList();
        }

        foreach (var ch in targets)
            ch.Writer.TryWrite(evt);
    }

    public async IAsyncEnumerable<ApprovalStatusChangedEvent> SubscribeAsync(
        string? lastEventId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var subscriberId = Guid.NewGuid();
        var channel = Channel.CreateBounded<ApprovalStatusChangedEvent>(new BoundedChannelOptions(128)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });

        List<ApprovalStatusChangedEvent> replay = [];
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(lastEventId))
            {
                var found = false;
                foreach (var item in _replayBuffer)
                {
                    if (found)
                        replay.Add(item);
                    else if (string.Equals(item.EventId, lastEventId.Trim(), StringComparison.Ordinal))
                        found = true;
                }
            }

            _subscribers[subscriberId] = channel;
        }

        try
        {
            foreach (var item in replay)
                yield return item;

            await foreach (var evt in channel.Reader.ReadAllAsync(cancellationToken))
                yield return evt;
        }
        finally
        {
            lock (_gate)
                _subscribers.Remove(subscriberId);

            channel.Writer.TryComplete();
        }
    }
}
