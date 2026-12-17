using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Common;

public sealed class InProcessDomainEventDispatcher(IPublisher publisher) : IDomainEventDispatcher
{
    public async Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default)
    {
        foreach (var domainEvent in domainEvents)
        {
            await publisher.Publish(new DomainEventNotification(domainEvent), cancellationToken);
        }
    }
}
