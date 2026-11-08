using Hemou.SharedKernel;

namespace Hemou.Application.Common;

/// <summary>
/// Dispatches post-commit domain events for lightweight in-process notifications only.
/// </summary>
public interface IDomainEventDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> domainEvents, CancellationToken cancellationToken = default);
}
