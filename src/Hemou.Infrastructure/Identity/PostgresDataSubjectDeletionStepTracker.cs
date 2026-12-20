using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Domain.Identity;
using Hemou.Infrastructure.Persistence;

namespace Hemou.Infrastructure.Identity;

public sealed class PostgresDataSubjectDeletionStepTracker(
    IDbConnectionFactory connectionFactory,
    IIntegrationEventOutbox? outbox = null,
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
        var becameCompleted = false;

        await using (var conn = await connectionFactory.OpenConnectionAsync(cancellationToken))
        await using (var tx = await conn.BeginTransactionAsync(cancellationToken))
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
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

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

                becameCompleted = true;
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

            await tx.CommitAsync(cancellationToken);
        }

        if (becameCompleted && outbox is not null)
        {
            await outbox.PersistImmediateAsync(
                new DataSubjectDeletionCompletedV1(
                    Guid.NewGuid(),
                    nowUtc,
                    requestId.ToString("D"),
                    requestId),
                cancellationToken);
        }
    }
}
