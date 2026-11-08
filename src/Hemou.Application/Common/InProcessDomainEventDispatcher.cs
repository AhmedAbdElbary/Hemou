using Hemou.SharedKernel;

namespace Hemou.Application.Common;

public sealed class InProcessDomainEventDispatcher : IDomainEventDispatcher
{
    public Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}
