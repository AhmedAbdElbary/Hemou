using System.Text.Json;
using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Infrastructure.Persistence;
using Mediator;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class GetDocumentDetailHandler(IDbConnectionFactory connectionFactory)
    : IQueryHandler<GetDocumentDetailQuery, DocumentDetailDto?>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async ValueTask<DocumentDetailDto?> Handle(
        GetDocumentDetailQuery query,
        CancellationToken cancellationToken)
    {
        if (query.CallerPrincipals.Count == 0)
            return null;

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var row = await conn.QuerySingleOrDefaultAsync<DocumentDetailRow>(
            """
            SELECT id AS Id,
                   source AS Source,
                   external_id AS ExternalId,
                   title AS Title,
                   file_name AS FileName,
                   extension AS Extension,
                   declared_mime_type AS DeclaredMimeType,
                   detected_mime_type AS DetectedMimeType,
                   size_bytes AS SizeBytes,
                   content_hash AS ContentHash,
                   level AS Level,
                   status AS Status,
                   document_type AS DocumentType,
                   metadata::text AS MetadataJson,
                   warnings::text AS WarningsJson,
                   parser_name AS ParserName,
                   parser_version AS ParserVersion,
                   extractor_version AS ExtractorVersion,
                   embedding_model AS EmbeddingModel,
                   index_profile AS IndexProfile,
                   is_outdated AS IsOutdated,
                   error_message AS ErrorMessage,
                   created_at AS CreatedAtUtc,
                   updated_at AS UpdatedAtUtc,
                   version AS Version
            FROM knowledge.documents
            WHERE id = @id
              AND status <> 'Deleted'
              AND allowed_principals && @principals;
            """,
            new { id = query.DocumentId, principals = query.CallerPrincipals.ToArray() });

        if (row is null)
            return null;

        var metadata = JsonSerializer.Deserialize<Dictionary<string, string>>(row.MetadataJson, JsonOptions)
            ?? new Dictionary<string, string>();
        var warnings = JsonSerializer.Deserialize<List<string>>(row.WarningsJson, JsonOptions)
            ?? new List<string>();

        return new DocumentDetailDto(
            row.Id,
            row.Source,
            row.ExternalId,
            row.Title,
            row.FileName,
            row.Extension,
            row.DeclaredMimeType,
            row.DetectedMimeType,
            row.SizeBytes,
            row.ContentHash.TrimEnd(),
            row.Level,
            row.Status,
            row.DocumentType,
            metadata,
            warnings,
            row.ParserName,
            row.ParserVersion,
            row.ExtractorVersion,
            row.EmbeddingModel,
            row.IndexProfile,
            row.IsOutdated,
            row.ErrorMessage,
            new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc)),
            row.Version);
    }

    private sealed class DocumentDetailRow
    {
        public Guid Id { get; init; }
        public string Source { get; init; } = string.Empty;
        public string ExternalId { get; init; } = string.Empty;
        public string Title { get; init; } = string.Empty;
        public string FileName { get; init; } = string.Empty;
        public string Extension { get; init; } = string.Empty;
        public string DeclaredMimeType { get; init; } = string.Empty;
        public string DetectedMimeType { get; init; } = string.Empty;
        public long SizeBytes { get; init; }
        public string ContentHash { get; init; } = string.Empty;
        public string Level { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public string DocumentType { get; init; } = string.Empty;
        public string MetadataJson { get; init; } = "{}";
        public string WarningsJson { get; init; } = "[]";
        public string? ParserName { get; init; }
        public string? ParserVersion { get; init; }
        public string? ExtractorVersion { get; init; }
        public string? EmbeddingModel { get; init; }
        public string? IndexProfile { get; init; }
        public bool IsOutdated { get; init; }
        public string? ErrorMessage { get; init; }
        public DateTime CreatedAtUtc { get; init; }
        public DateTime UpdatedAtUtc { get; init; }
        public int Version { get; init; }
    }
}
