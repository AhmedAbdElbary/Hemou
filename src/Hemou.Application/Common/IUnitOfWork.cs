using Hemou.SharedKernel;

namespace Hemou.Application.Common;

public interface IUnitOfWork
{
    Task BeginAsync(CancellationToken cancellationToken = default);
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task CommitAsync(CancellationToken cancellationToken = default);
    Task RollbackAsync(CancellationToken cancellationToken = default);
    IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents();
}
