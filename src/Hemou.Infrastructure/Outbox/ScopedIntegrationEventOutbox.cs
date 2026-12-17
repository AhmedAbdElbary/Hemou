using System.Text.Json;
using Dapper;
using Hemou.Application.Common;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Outbox;

/// <summary>
/// Scoped outbox buffer that flushes enqueued events on <see cref="IUnitOfWork.CommitAsync"/>.
/// Throws <see cref="InvalidOperationException"/> on scope disposal if events were enqueued
/// without a committing unit of work (use <see cref="PersistImmediateAsync"/> outside UoW).
/// </summary>
public sealed class ScopedIntegrationEventOutbox(IDbConnectionFactory connectionFactory)
    : IIntegrationEventOutbox, IDisposable, IAsyncDisposable
{
    private readonly List<IIntegrationEvent> _pending = [];

    public void Enqueue(IIntegrationEvent integrationEvent)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);
        _pending.Add(integrationEvent);
    }

    public IReadOnlyList<IIntegrationEvent> Drain()
    {
        if (_pending.Count == 0)
            return [];

        var copy = _pending.ToArray();
        _pending.Clear();
        return copy;
    }

    public void Dispose()
    {
        if (_pending.Count > 0)
        {
            var count = _pending.Count;
            _pending.Clear();
            throw new InvalidOperationException(
                $"ScopedIntegrationEventOutbox disposed with {count} undrained integration event(s). Use IUnitOfWork or PersistImmediateAsync.");
        }
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }

    public async Task PersistImmediateAsync(
        IIntegrationEvent integrationEvent,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(integrationEvent);

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var payloadJson = JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType());

        const string sql = """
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

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                integrationEvent.EventId,
                integrationEvent.OccurredAtUtc,
                integrationEvent.EventType,
                integrationEvent.SchemaVersion,
                PayloadJson = payloadJson,
                integrationEvent.CorrelationId
            },
            cancellationToken: cancellationToken));
    }
}
