using Dapper;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Outbox;

public sealed class OutboxDispatcherService(
    IServiceScopeFactory scopeFactory,
    IDbConnectionFactory connectionFactory,
    IOptions<OutboxOptions> options,
    ILogger<OutboxDispatcherService> logger) : BackgroundService
{
    public async Task<int> DispatchBatchAsync(CancellationToken cancellationToken = default)
    {
        var opts = options.Value;
        var claimToken = Guid.NewGuid();
        var claimedUntil = DateTimeOffset.UtcNow.AddSeconds(opts.ClaimLeaseSeconds);

        List<OutboxMessageRecord> claimed;
        await using (var conn = await connectionFactory.OpenConnectionAsync(cancellationToken))
        {
            const string claimSql = """
                WITH next_batch AS (
                    SELECT id
                    FROM hemou_meta.outbox_messages
                    WHERE processed_at IS NULL
                      AND attempt_count < @MaxRetryAttempts
                      AND (claimed_until IS NULL OR claimed_until < now())
                    ORDER BY occurred_at ASC, id ASC
                    LIMIT @BatchSize
                    FOR UPDATE SKIP LOCKED
                )
                UPDATE hemou_meta.outbox_messages AS m
                SET claim_token = @ClaimToken,
                    claimed_until = @ClaimedUntil
                FROM next_batch
                WHERE m.id = next_batch.id
                RETURNING
                    m.id AS Id,
                    m.event_id AS EventId,
                    m.occurred_at AS OccurredAtUtc,
                    m.event_type AS EventType,
                    m.schema_version AS SchemaVersion,
                    m.payload_json::text AS PayloadJson,
                    m.correlation_id AS CorrelationId,
                    m.attempt_count AS AttemptCount;
                """;

            claimed = (await conn.QueryAsync<OutboxMessageRecord>(new CommandDefinition(
                claimSql,
                new
                {
                    opts.MaxRetryAttempts,
                    opts.BatchSize,
                    ClaimToken = claimToken,
                    ClaimedUntil = claimedUntil
                },
                cancellationToken: cancellationToken))).ToList();
        }

        if (claimed.Count == 0)
            return 0;

        var processedCount = 0;
        foreach (var message in claimed)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var consumers = scope.ServiceProvider.GetServices<IOutboxConsumer>();
                foreach (var consumer in consumers)
                    await consumer.ConsumeAsync(message, cancellationToken);

                await MarkProcessedAsync(message.Id, claimToken, cancellationToken);
                processedCount++;
            }
            catch (Exception ex)
            {
                var nextAttempt = message.AttemptCount + 1;
                if (nextAttempt >= opts.MaxRetryAttempts)
                {
                    logger.LogWarning(
                        "Dead-lettering outbox message {OutboxId} ({EventType}, EventId={EventId}) after {AttemptCount} failed attempts.",
                        message.Id,
                        message.EventType,
                        message.EventId,
                        nextAttempt);
                }
                else
                {
                    logger.LogWarning(
                        ex,
                        "Failed dispatching outbox message {OutboxId} ({EventType}, EventId={EventId}), attempt {AttemptCount}/{MaxRetryAttempts}.",
                        message.Id,
                        message.EventType,
                        message.EventId,
                        nextAttempt,
                        opts.MaxRetryAttempts);
                }

                await MarkFailedAsync(message.Id, claimToken, opts.MaxRetryAttempts, ex.Message, cancellationToken);
            }
        }

        return processedCount;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromMilliseconds(options.Value.PollIntervalMs);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var count = await DispatchBatchAsync(stoppingToken);
                if (count > 0)
                    continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled error in OutboxDispatcherService loop.");
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task MarkProcessedAsync(long id, Guid claimToken, CancellationToken cancellationToken)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        const string sql = """
            UPDATE hemou_meta.outbox_messages
            SET processed_at = now(),
                claim_token = NULL,
                claimed_until = NULL,
                error = NULL
            WHERE id = @Id
              AND claim_token = @ClaimToken;
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { Id = id, ClaimToken = claimToken },
            cancellationToken: cancellationToken));
    }

    private async Task MarkFailedAsync(long id, Guid claimToken, int maxRetryAttempts, string error, CancellationToken cancellationToken)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        var truncatedError = error.Length > 950 ? error[..950] : error;
        const string sql = """
            UPDATE hemou_meta.outbox_messages
            SET attempt_count = attempt_count + 1,
                claim_token = NULL,
                claimed_until = NULL,
                error = CASE
                    WHEN attempt_count + 1 >= @MaxRetryAttempts THEN 'DEAD_LETTER: ' || @Error
                    ELSE @Error
                END
            WHERE id = @Id
              AND claim_token = @ClaimToken;
            """;

        await conn.ExecuteAsync(new CommandDefinition(
            sql,
            new { Id = id, ClaimToken = claimToken, MaxRetryAttempts = maxRetryAttempts, Error = truncatedError },
            cancellationToken: cancellationToken));
    }
}
