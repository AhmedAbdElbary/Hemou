using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Knowledge.Review;
using Hemou.Infrastructure.Persistence;
using Mediator;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class ListReviewItemsHandler(
    IDbConnectionFactory connectionFactory,
    IOptions<LibraryQueryOptions> options)
    : IQueryHandler<ListReviewItemsQuery, PagedResult<ReviewItemDto>>
{
    public async ValueTask<PagedResult<ReviewItemDto>> Handle(
        ListReviewItemsQuery query,
        CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize <= 0
            ? opts.DefaultPageSize
            : Math.Min(query.PageSize, opts.MaxPageSize);

        if (query.CallerPrincipals.Count == 0)
            return new PagedResult<ReviewItemDto>([], 0, page, pageSize);

        var parameters = new
        {
            principals = query.CallerPrincipals.ToArray(),
            status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim(),
            limit = pageSize,
            offset = (page - 1) * pageSize
        };

        const string whereClause = """
            WHERE d.status <> 'Deleted'
              AND d.allowed_principals && @principals
              AND (@status IS NULL OR r.status = @status)
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var totalCount = await conn.ExecuteScalarAsync<int>(
            $"""
            SELECT COUNT(*)
            FROM knowledge.review_items r
            JOIN knowledge.documents d ON d.id = r.document_id
            {whereClause};
            """,
            parameters);

        var rows = await conn.QueryAsync<ReviewItemRow>(
            $"""
            SELECT r.id AS Id,
                   r.document_id AS DocumentId,
                   d.title AS DocumentTitle,
                   d.file_name AS FileName,
                   d.document_type AS DocumentType,
                   r.field_name AS FieldName,
                   r.reason AS Reason,
                   r.status AS Status,
                   r.reviewer AS Reviewer,
                   r.decision AS Decision,
                   r.decision_note AS DecisionNote,
                   r.corrected_value AS CorrectedValue,
                   r.created_at AS CreatedAtUtc,
                   r.resolved_at AS ResolvedAtUtc
            FROM knowledge.review_items r
            JOIN knowledge.documents d ON d.id = r.document_id
            {whereClause}
            ORDER BY r.created_at DESC, r.id ASC
            LIMIT @limit OFFSET @offset;
            """,
            parameters);

        var items = rows.Select(r => new ReviewItemDto(
            r.Id,
            r.DocumentId,
            r.DocumentTitle,
            r.FileName,
            r.DocumentType,
            r.FieldName,
            r.Reason,
            r.Status,
            r.Reviewer,
            r.Decision,
            r.DecisionNote,
            r.CorrectedValue,
            new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc)),
            r.ResolvedAtUtc.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(r.ResolvedAtUtc.Value, DateTimeKind.Utc))
                : null)).ToArray();

        return new PagedResult<ReviewItemDto>(items, totalCount, page, pageSize);
    }
}
