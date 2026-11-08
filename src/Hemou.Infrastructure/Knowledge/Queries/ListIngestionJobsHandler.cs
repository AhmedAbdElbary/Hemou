using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Infrastructure.Persistence;
using Mediator;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class ListIngestionJobsHandler(
    IDbConnectionFactory connectionFactory,
    IOptions<LibraryQueryOptions> options)
    : IQueryHandler<ListIngestionJobsQuery, PagedResult<IngestionJobDto>>
{
    public async ValueTask<PagedResult<IngestionJobDto>> Handle(
        ListIngestionJobsQuery query,
        CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize <= 0
            ? opts.DefaultPageSize
            : Math.Min(query.PageSize, opts.MaxPageSize);

        var parameters = new
        {
            source = string.IsNullOrWhiteSpace(query.Source) ? null : query.Source.Trim(),
            limit = pageSize,
            offset = (page - 1) * pageSize
        };

        const string whereClause = "WHERE (@source IS NULL OR source = @source)";

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var totalCount = await conn.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM knowledge.ingestion_jobs {whereClause};",
            parameters);

        var rows = await conn.QueryAsync<IngestionJobRow>(
            $"""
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
            {whereClause}
            ORDER BY requested_at DESC, id ASC
            LIMIT @limit OFFSET @offset;
            """,
            parameters);

        var items = rows.Select(r => new IngestionJobDto(
            r.Id,
            r.Source,
            r.Kind,
            r.Status,
            r.Discovered,
            r.Processed,
            r.Skipped,
            r.Failed,
            r.Deleted,
            r.EmbeddingCalls,
            ToUtcOffset(r.RequestedAtUtc),
            ToNullableUtcOffset(r.StartedAtUtc),
            ToNullableUtcOffset(r.HeartbeatAtUtc),
            ToNullableUtcOffset(r.CompletedAtUtc),
            r.ErrorMessage)).ToList();

        return new PagedResult<IngestionJobDto>(items, totalCount, page, pageSize);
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
