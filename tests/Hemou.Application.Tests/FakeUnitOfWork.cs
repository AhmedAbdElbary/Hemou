using Hemou.Application.Common;
using Hemou.SharedKernel;

namespace Hemou.Application.Tests;

public sealed class FakeUnitOfWork : IUnitOfWork
{
    private readonly List<IDomainEvent> _events = [];

    public bool ThrowOnSaveChanges { get; set; }
    public int SaveChangesCount { get; private set; }

    public void EnqueueEvent(IDomainEvent domainEvent) => _events.Add(domainEvent);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (ThrowOnSaveChanges)
            throw new InvalidOperationException("Simulated SaveChanges failure.");

        SaveChangesCount++;
        return Task.FromResult(1);
    }

    public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents()
    {
        var copy = _events.ToArray();
        _events.Clear();
        return copy;
    }
}
