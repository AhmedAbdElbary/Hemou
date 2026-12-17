using Hemou.Application.Common;
using Hemou.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace Hemou.Infrastructure.Persistence;

public sealed class EfCoreUnitOfWork(
    HemouWriteDbContext dbContext,
    IDbSession dbSession) : IUnitOfWork, IDisposable, IAsyncDisposable
{
    private IDbContextTransaction? _transaction;

    public async Task BeginAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is not null)
            throw new InvalidOperationException("A unit of work transaction is already active.");

        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        _transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)_transaction.GetDbTransaction();
        dbSession.Attach(connection, transaction);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is null)
            throw new InvalidOperationException("No active unit of work transaction to commit.");

        try
        {
            await _transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
            dbSession.Clear();
            await dbContext.Database.CloseConnectionAsync();
        }
    }

    public async Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        if (_transaction is null)
            return;

        try
        {
            await _transaction.RollbackAsync(cancellationToken);
        }
        finally
        {
            await _transaction.DisposeAsync();
            _transaction = null;
            dbSession.Clear();
            await dbContext.Database.CloseConnectionAsync();
        }
    }

    public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents()
    {
        var aggregates = dbContext.ChangeTracker
            .Entries<IHasDomainEvents>()
            .Select(e => e.Entity)
            .Where(e => e.DomainEvents.Count > 0)
            .ToArray();

        var events = aggregates
            .SelectMany(a => a.DomainEvents)
            .ToArray();

        foreach (var aggregate in aggregates)
            aggregate.ClearDomainEvents();

        return events;
    }

    public void Dispose()
    {
        if (_transaction is not null)
        {
            _transaction.Dispose();
            _transaction = null;
            dbSession.Clear();
            dbContext.Database.CloseConnection();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync();
            _transaction = null;
            dbSession.Clear();
            await dbContext.Database.CloseConnectionAsync();
        }
    }
}
