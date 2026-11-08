using Hemou.Application.Common;
using Hemou.SharedKernel;

namespace Hemou.Application.Tests;

public sealed class FakeUnitOfWork : IUnitOfWork
{
    private readonly List<IDomainEvent> _events = [];

    public bool ThrowOnSaveChanges { get; set; }
    public int BeginCount { get; private set; }
    public int SaveChangesCount { get; private set; }
    public int CommitCount { get; private set; }
    public int RollbackCount { get; private set; }

    public void EnqueueEvent(IDomainEvent domainEvent) => _events.Add(domainEvent);

    public Task BeginAsync(CancellationToken cancellationToken = default)
    {
        BeginCount++;
        return Task.CompletedTask;
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        if (ThrowOnSaveChanges)
            throw new InvalidOperationException("Simulated SaveChanges failure.");

        SaveChangesCount++;
        return Task.FromResult(1);
    }

    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        CommitCount++;
        return Task.CompletedTask;
    }

    public Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        RollbackCount++;
        return Task.CompletedTask;
    }

    public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents()
    {
        var copy = _events.ToArray();
        _events.Clear();
        return copy;
    }
}
