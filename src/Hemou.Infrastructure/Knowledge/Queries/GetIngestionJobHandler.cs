using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Infrastructure.Persistence;
using Mediator;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class GetIngestionJobHandler(IDbConnectionFactory connectionFactory)
    : IQueryHandler<GetIngestionJobQuery, IngestionJobDto?>
{
    public async ValueTask<IngestionJobDto?> Handle(
        GetIngestionJobQuery query,
        CancellationToken cancellationToken)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var row = await conn.QuerySingleOrDefaultAsync<IngestionJobRow>(
            """
            SELECT id AS Id,
                   source AS Source,
                   kind AS Kind,
                   status AS Status,
                   discovered AS Discovered,
                   processed AS Processed,
                   skipped AS Skipped,
                   failed AS Failed,
                   deleted AS Deleted,
                   embedding_calls AS EmbeddingCalls,
                   requested_at AS RequestedAtUtc,
                   started_at AS StartedAtUtc,
                   heartbeat_at AS HeartbeatAtUtc,
                   completed_at AS CompletedAtUtc,
                   error_message AS ErrorMessage,
                   created_by AS CreatedBy
            FROM knowledge.ingestion_jobs
            WHERE id = @id;
            """,
            new { id = query.JobId });

        if (row is null)
            return null;

        return new IngestionJobDto(
            row.Id,
            row.Source,
            row.Kind,
            row.Status,
            row.Discovered,
            row.Processed,
            row.Skipped,
            row.Failed,
            row.Deleted,
            row.EmbeddingCalls,
            ToUtcOffset(row.RequestedAtUtc),
            ToNullableUtcOffset(row.StartedAtUtc),
            ToNullableUtcOffset(row.HeartbeatAtUtc),
            ToNullableUtcOffset(row.CompletedAtUtc),
            row.ErrorMessage,
            row.CreatedBy);
    }

    private static DateTimeOffset ToUtcOffset(DateTime dt) =>
        new(DateTime.SpecifyKind(dt, DateTimeKind.Utc));

    private static DateTimeOffset? ToNullableUtcOffset(DateTime? dt) =>
        dt is { } value ? ToUtcOffset(value) : null;
}
