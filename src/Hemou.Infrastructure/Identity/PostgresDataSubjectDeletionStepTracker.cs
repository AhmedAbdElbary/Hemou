using System.Data.Common;
using System.Text.Json;
using Dapper;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Identity;

public sealed class PostgresDataSubjectDeletionStepTracker(
    IDbConnectionFactory connectionFactory,
    IDbSession dbSession,
    TimeProvider? timeProvider = null) : IDataSubjectDeletionStepTracker
{
    public async Task MarkStepCompletedAsync(
        Guid requestId,
        string stepName,
        CancellationToken cancellationToken = default)
    {
        if (requestId == Guid.Empty || string.IsNullOrWhiteSpace(stepName))
            return;

        var normalizedStep = stepName.Trim();
        var nowUtc = (timeProvider ?? TimeProvider.System).GetUtcNow().ToUniversalTime();

        if (dbSession.Connection is not null && dbSession.Transaction is not null)
        {
            await MarkStepInternalAsync(
                dbSession.Connection,
                dbSession.Transaction,
                requestId,
                normalizedStep,
                nowUtc,
                cancellationToken);
            return;
        }

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        await MarkStepInternalAsync(conn, tx, requestId, normalizedStep, nowUtc, cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private static async Task MarkStepInternalAsync(
        DbConnection conn,
        DbTransaction tx,
        Guid requestId,
        string normalizedStep,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        const string lockSql = """
            SELECT
                status AS Status,
                completed_steps AS CompletedSteps
            FROM identity.data_subject_requests
            WHERE id = @Id
            FOR UPDATE;
            """;

        var row = await conn.QuerySingleOrDefaultAsync<(string Status, string[]? CompletedSteps)>(
            new CommandDefinition(lockSql, new { Id = requestId }, transaction: tx, cancellationToken: cancellationToken));

        if (row == default || string.Equals(row.Status, nameof(DataSubjectRequestStatus.Failed), StringComparison.Ordinal))
            return;

        var steps = (row.CompletedSteps ?? []).ToList();
        if (!steps.Contains(normalizedStep, StringComparer.Ordinal))
            steps.Add(normalizedStep);

        var allDone = DataSubjectRequest.AllDeletionSteps.All(
            s => steps.Contains(s, StringComparer.Ordinal));

        if (allDone && !string.Equals(row.Status, nameof(DataSubjectRequestStatus.Completed), StringComparison.Ordinal))
        {
            const string completeSql = """
                UPDATE identity.data_subject_requests
                SET completed_steps = @Steps,
                    status = @Status,
                    completed_at_utc = @CompletedAtUtc
                WHERE id = @Id;
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                completeSql,
                new
                {
                    Id = requestId,
                    Steps = steps.ToArray(),
                    Status = nameof(DataSubjectRequestStatus.Completed),
                    CompletedAtUtc = nowUtc
                },
                transaction: tx,
                cancellationToken: cancellationToken));

            var completionEvent = new DataSubjectDeletionCompletedV1(
                Guid.NewGuid(),
                nowUtc,
                requestId.ToString("D"),
                requestId);
            var payloadJson = JsonSerializer.Serialize(completionEvent);

            const string outboxSql = """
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
                outboxSql,
                new
                {
                    completionEvent.EventId,
                    completionEvent.OccurredAtUtc,
                    completionEvent.EventType,
                    completionEvent.SchemaVersion,
                    PayloadJson = payloadJson,
                    completionEvent.CorrelationId
                },
                transaction: tx,
                cancellationToken: cancellationToken));
        }
        else
        {
            const string updateStepsSql = """
                UPDATE identity.data_subject_requests
                SET completed_steps = @Steps
                WHERE id = @Id;
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                updateStepsSql,
                new { Id = requestId, Steps = steps.ToArray() },
                transaction: tx,
                cancellationToken: cancellationToken));
        }
    }
}
