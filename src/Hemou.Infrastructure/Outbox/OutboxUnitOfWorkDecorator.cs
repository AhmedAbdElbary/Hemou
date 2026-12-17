using System.Data;
using System.Text.Json;
using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Outbox;

public sealed class OutboxUnitOfWorkDecorator(
    IUnitOfWork inner,
    IIntegrationEventOutbox outbox,
    IDbSession dbSession,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheMutationTracker? cacheMutationTracker = null,
    IRetrievalCacheEpochStore? cacheEpochStore = null) : IUnitOfWork, IDisposable, IAsyncDisposable
{
    private const string InsertOutboxSql = """
        INSERT INTO hemou_meta.outbox_messages (
            event_id,
            occurred_at,
            event_type,
            schema_version,
            payload_json,
            correlation_id
        ) VALUES (
            @EventId,
            @OccurredAtUtc,
            @EventType,
            @SchemaVersion,
            CAST(@PayloadJson AS jsonb),
            @CorrelationId
        )
        ON CONFLICT (event_id) DO NOTHING;
        """;

    public Task BeginAsync(CancellationToken cancellationToken = default) =>
        inner.BeginAsync(cancellationToken);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) =>
        inner.SaveChangesAsync(cancellationToken);

    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        var events = outbox.Drain();
        if (events.Count > 0)
        {
            var connection = dbSession.Connection
                ?? throw new InvalidOperationException("Cannot flush outbox events without an active DB connection.");
            var transaction = dbSession.Transaction
                ?? throw new InvalidOperationException("Cannot flush outbox events without an active DB transaction.");

            foreach (var evt in events)
            {
                var payloadJson = JsonSerializer.Serialize(evt, evt.GetType());
                await connection.ExecuteAsync(new CommandDefinition(
                    InsertOutboxSql,
                    new
                    {
                        evt.EventId,
                        evt.OccurredAtUtc,
                        evt.EventType,
                        evt.SchemaVersion,
                        PayloadJson = payloadJson,
                        evt.CorrelationId
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
            }
        }

        var cacheDirty = cacheMutationTracker?.IsDirty == true;
        var dirtyReason = cacheMutationTracker?.Reason ?? "uow-commit";
        if (cacheDirty &&
            cacheEpochStore is not null &&
            dbSession.Connection is { State: ConnectionState.Open } activeConnection &&
            dbSession.Transaction is { } activeTransaction)
        {
            await cacheEpochStore.AdvanceEpochAndNotifyAsync(
                activeConnection,
                activeTransaction,
                dirtyReason,
                cancellationToken);
        }

        await inner.CommitAsync(cancellationToken);
        cacheMutationTracker?.Reset();
        if (cacheDirty)
            retrievalCache?.InvalidateAll();
    }

    public Task RollbackAsync(CancellationToken cancellationToken = default)
    {
        outbox.Drain();
        cacheMutationTracker?.Reset();
        return inner.RollbackAsync(cancellationToken);
    }

    public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents() =>
        inner.CollectAndClearDomainEvents();

    public void Dispose()
    {
        if (inner is IDisposable disposable)
            disposable.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (inner is IAsyncDisposable asyncDisposable)
            await asyncDisposable.DisposeAsync();
    }
}
