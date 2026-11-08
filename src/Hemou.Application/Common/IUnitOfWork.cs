using Hemou.SharedKernel;

namespace Hemou.Application.Common;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents();
}
