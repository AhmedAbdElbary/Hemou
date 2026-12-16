using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Hemou.Application.Workflow;

namespace Hemou.Infrastructure.Workflow;

public sealed class InMemoryApprovalEventBroadcaster(
    int subscriberChannelCapacity = 128) : IApprovalEventBroadcaster
{
    private const int MaxReplayEvents = 256;
    private readonly int _subscriberCapacity = Math.Max(1, subscriberChannelCapacity);
    private readonly object _gate = new();
    private readonly LinkedList<ApprovalStatusChangedEvent> _replayBuffer = [];
    private readonly Dictionary<Guid, Channel<ApprovalStatusChangedEvent>> _subscribers = [];

    public void Publish(ApprovalStatusChangedEvent evt)
    {
        ArgumentNullException.ThrowIfNull(evt);

        List<KeyValuePair<Guid, Channel<ApprovalStatusChangedEvent>>> targets;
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

            targets = _subscribers.ToList();
        }

        foreach (var (subscriberId, ch) in targets)
        {
            if (!ch.Writer.TryWrite(evt))
            {
                lock (_gate)
                    _subscribers.Remove(subscriberId);

                ch.Writer.TryComplete();
            }
        }
    }

    public async IAsyncEnumerable<ApprovalStatusChangedEvent> SubscribeAsync(
        string? lastEventId,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var subscriberId = Guid.NewGuid();
        var channel = Channel.CreateBounded<ApprovalStatusChangedEvent>(new BoundedChannelOptions(_subscriberCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

        List<ApprovalStatusChangedEvent> replay = [];
        lock (_gate)
        {
            if (!string.IsNullOrWhiteSpace(lastEventId))
            {
                var trimmedId = lastEventId.Trim();
                var found = false;
                foreach (var item in _replayBuffer)
                {
                    if (found)
                        replay.Add(item);
                    else if (string.Equals(item.EventId, trimmedId, StringComparison.Ordinal))
                        found = true;
                }

                if (!found)
                {
                    var now = DateTimeOffset.UtcNow;
                    replay.Add(new ApprovalStatusChangedEvent(
                        $"resync:{now.ToUnixTimeMilliseconds()}",
                        Guid.Empty,
                        Guid.Empty,
                        string.Empty,
                        string.Empty,
                        "ResyncRequired",
                        string.Empty,
                        [],
                        now));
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
