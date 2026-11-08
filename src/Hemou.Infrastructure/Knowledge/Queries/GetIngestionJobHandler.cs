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
                   error_message AS ErrorMessage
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
            row.ErrorMessage);
    }

    private static DateTimeOffset ToUtcOffset(DateTime dt) =>
        new(DateTime.SpecifyKind(dt, DateTimeKind.Utc));

    private static DateTimeOffset? ToNullableUtcOffset(DateTime? dt) =>
        dt is { } value ? ToUtcOffset(value) : null;

    private sealed class IngestionJobRow
    {
        public Guid Id { get; init; }
        public string Source { get; init; } = string.Empty;
        public string Kind { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public int Discovered { get; init; }
        public int Processed { get; init; }
        public int Skipped { get; init; }
        public int Failed { get; init; }
        public int Deleted { get; init; }
        public int EmbeddingCalls { get; init; }
        public DateTime RequestedAtUtc { get; init; }
        public DateTime? StartedAtUtc { get; init; }
        public DateTime? HeartbeatAtUtc { get; init; }
        public DateTime? CompletedAtUtc { get; init; }
        public string? ErrorMessage { get; init; }
    }
}
