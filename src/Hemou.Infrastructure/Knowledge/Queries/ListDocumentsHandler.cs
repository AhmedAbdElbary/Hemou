using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Infrastructure.Persistence;
using Mediator;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class ListDocumentsHandler(
    IDbConnectionFactory connectionFactory,
    IOptions<LibraryQueryOptions> options)
    : IQueryHandler<ListDocumentsQuery, PagedResult<DocumentSummaryDto>>
{
    private static readonly Dictionary<string, string> SortColumnMap = new(StringComparer.OrdinalIgnoreCase)
    {
        ["updatedAt"] = "updated_at",
        ["createdAt"] = "created_at",
        ["title"] = "title",
        ["fileName"] = "file_name",
        ["sizeBytes"] = "size_bytes",
        ["status"] = "status",
        ["level"] = "level"
    };

    public async ValueTask<PagedResult<DocumentSummaryDto>> Handle(
        ListDocumentsQuery query,
        CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize <= 0
            ? opts.DefaultPageSize
            : Math.Min(query.PageSize, opts.MaxPageSize);

        if (query.CallerPrincipals.Count == 0)
            return new PagedResult<DocumentSummaryDto>([], 0, page, pageSize);

        var sortColumn = query.SortBy is not null && SortColumnMap.TryGetValue(query.SortBy, out var mapped)
            ? mapped
            : "updated_at";

        var sortDir = string.Equals(query.SortDirection, "asc", StringComparison.OrdinalIgnoreCase)
            ? "ASC"
            : "DESC";

        var searchPattern = string.IsNullOrWhiteSpace(query.Search)
            ? null
            : $"%{EscapeLike(query.Search.Trim())}%";

        var revisionMode = string.IsNullOrWhiteSpace(query.RevisionFilter)
            ? "current"
            : query.RevisionFilter.Trim().ToLowerInvariant();

        bool? isCurrentFilter = revisionMode switch
        {
            "all" => null,
            "superseded" => false,
            _ => true
        };

        var parameters = new
        {
            principals = query.CallerPrincipals.ToArray(),
            source = string.IsNullOrWhiteSpace(query.Source) ? null : query.Source.Trim(),
            status = string.IsNullOrWhiteSpace(query.Status) ? null : query.Status.Trim(),
            level = string.IsNullOrWhiteSpace(query.Level) ? null : query.Level.Trim(),
            documentType = string.IsNullOrWhiteSpace(query.DocumentType) ? null : query.DocumentType.Trim(),
            isCurrent = isCurrentFilter,
            metadataKey = string.IsNullOrWhiteSpace(query.MetadataKey) ? null : query.MetadataKey.Trim(),
            metadataValue = string.IsNullOrWhiteSpace(query.MetadataValue) ? null : query.MetadataValue.Trim(),
            search = searchPattern,
            limit = pageSize,
            offset = (page - 1) * pageSize
        };

        const string whereClause = """
            WHERE d.status <> 'Deleted'
              AND (@isCurrent IS NULL OR d.is_current_revision = @isCurrent)
              AND d.allowed_principals && @principals
              AND NOT EXISTS (
                  WITH RECURSIVE ancestors AS (
                      SELECT cur.parent_document_id
                      FROM knowledge.documents cur
                      WHERE cur.id = d.id
                      UNION ALL
                      SELECT p.parent_document_id
                      FROM knowledge.documents p
                      JOIN ancestors a ON a.parent_document_id = p.id
                      WHERE a.parent_document_id IS NOT NULL
                  )
                  SELECT 1
                  FROM ancestors a
                  JOIN knowledge.documents anc ON anc.id = a.parent_document_id
                  WHERE anc.status = 'Deleted' OR NOT (anc.allowed_principals && @principals)
              )
              AND (@source IS NULL OR d.source = @source)
              AND (@status IS NULL OR d.status = @status)
              AND (@level IS NULL OR d.level = @level)
              AND (@documentType IS NULL OR d.document_type = @documentType)
              AND (@metadataKey IS NULL OR d.metadata ->> @metadataKey = @metadataValue)
              AND (@search IS NULL OR d.file_name ILIKE @search ESCAPE '\' OR d.title ILIKE @search ESCAPE '\' OR d.metadata::text ILIKE @search ESCAPE '\')
            """;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var totalCount = await conn.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM knowledge.documents d {whereClause};",
            parameters);

        var rows = await conn.QueryAsync<DocumentSummaryRow>(
            $"""
            SELECT d.id AS Id,
                   d.source AS Source,
                   d.external_id AS ExternalId,
                   d.title AS Title,
                   d.file_name AS FileName,
                   d.extension AS Extension,
                   d.detected_mime_type AS DetectedMimeType,
                   d.size_bytes AS SizeBytes,
                   d.level AS Level,
                   d.status AS Status,
                   d.document_type AS DocumentType,
                   d.is_outdated AS IsOutdated,
                   d.created_at AS CreatedAtUtc,
                   d.updated_at AS UpdatedAtUtc
            FROM knowledge.documents d
            {whereClause}
            ORDER BY d.{sortColumn} {sortDir}, d.id ASC
            LIMIT @limit OFFSET @offset;
            """,
            parameters);

        var items = rows.Select(r => new DocumentSummaryDto(
            r.Id,
            r.Source,
            r.ExternalId,
            r.Title,
            r.FileName,
            r.Extension,
            r.DetectedMimeType,
            r.SizeBytes,
            r.Level,
            r.Status,
            r.DocumentType,
            r.IsOutdated,
            new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(r.UpdatedAtUtc, DateTimeKind.Utc)))).ToList();

        return new PagedResult<DocumentSummaryDto>(items, totalCount, page, pageSize);
    }

    private static string EscapeLike(string value) =>
        value
            .Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);
}
