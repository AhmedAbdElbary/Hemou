using System.Text.Json;
using Dapper;
using Hemou.Application.Knowledge.Queries;
using Hemou.Domain.Knowledge.Extraction;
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
            WITH RECURSIVE ancestor_chain AS (
                SELECT id, parent_document_id, allowed_principals, status
                FROM knowledge.documents
                WHERE id = @id
                UNION ALL
                SELECT p.id, p.parent_document_id, p.allowed_principals, p.status
                FROM knowledge.documents p
                JOIN ancestor_chain a ON a.parent_document_id = p.id
            )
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
                   classification_confidence AS ClassificationConfidence,
                   classification_method AS ClassificationMethod,
                   classifier_version AS ClassifierVersion,
                   extractor_version AS ExtractorVersion,
                   revision_group_id AS RevisionGroupId,
                   revision_label AS RevisionLabel,
                   is_current_revision AS IsCurrentRevision,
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
              AND allowed_principals && @principals
              AND NOT EXISTS (
                  SELECT 1 FROM ancestor_chain a
                  WHERE a.status = 'Deleted' OR NOT (a.allowed_principals && @principals)
              );
            """,
            new { id = query.DocumentId, principals = query.CallerPrincipals.ToArray() });

        if (row is null)
            return null;

        var metadata = JsonSerializer.Deserialize<Dictionary<string, string>>(row.MetadataJson, JsonOptions)
            ?? new Dictionary<string, string>();
        var warnings = JsonSerializer.Deserialize<List<string>>(row.WarningsJson, JsonOptions)
            ?? new List<string>();

        var fieldRows = await conn.QueryAsync<ExtractedFieldRow>(
            """
            SELECT id AS Id,
                   field_name AS FieldName,
                   value AS Value,
                   normalized_value AS NormalizedValue,
                   confidence AS Confidence,
                   method AS Method,
                   page AS Page,
                   page_width_pdf_units AS PageWidthPdfUnits,
                   page_height_pdf_units AS PageHeightPdfUnits,
                   bbox::text AS BboxJson,
                   is_personal_data AS IsPersonalData,
                   is_human_corrected AS IsHumanCorrected,
                   corrected_by AS CorrectedBy,
                   corrected_at AS CorrectedAtUtc,
                   version AS Version,
                   extractor_version AS ExtractorVersion
            FROM knowledge.extracted_fields
            WHERE document_id = @id
            ORDER BY field_name ASC;
            """,
            new { id = query.DocumentId });

        var extractedFields = fieldRows.Select(f => new ExtractedFieldDto(
            f.Id,
            f.FieldName,
            f.Value,
            f.NormalizedValue,
            f.Confidence,
            f.Method,
            f.Page,
            f.PageWidthPdfUnits,
            f.PageHeightPdfUnits,
            string.IsNullOrWhiteSpace(f.BboxJson) ? null : JsonSerializer.Deserialize<BoundingBox>(f.BboxJson, JsonOptions),
            f.IsPersonalData,
            f.IsHumanCorrected,
            f.CorrectedBy,
            f.CorrectedAtUtc.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(f.CorrectedAtUtc.Value, DateTimeKind.Utc))
                : null,
            f.Version,
            f.ExtractorVersion)).ToArray();

        IReadOnlyList<RevisionHistoryEntryDto> revisionHistory = [];
        if (row.RevisionGroupId.HasValue)
        {
            var revRows = await conn.QueryAsync<RevisionHistoryRow>(
                """
                SELECT id AS DocumentId,
                       title AS Title,
                       file_name AS FileName,
                       revision_label AS RevisionLabel,
                       status AS Status,
                       is_current_revision AS IsCurrentRevision,
                       created_at AS CreatedAtUtc
                FROM knowledge.documents
                WHERE revision_group_id = @groupId
                  AND status <> 'Deleted'
                  AND allowed_principals && @principals
                ORDER BY is_current_revision DESC, created_at DESC;
                """,
                new { groupId = row.RevisionGroupId.Value, principals = query.CallerPrincipals.ToArray() });

            revisionHistory = revRows.Select(r => new RevisionHistoryEntryDto(
                r.DocumentId,
                r.Title,
                r.FileName,
                r.RevisionLabel,
                r.Status,
                r.IsCurrentRevision,
                new DateTimeOffset(DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc)))).ToArray();
        }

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
            row.ClassificationConfidence,
            row.ClassificationMethod,
            row.ClassifierVersion,
            row.ExtractorVersion,
            row.RevisionGroupId,
            row.RevisionLabel,
            row.IsCurrentRevision,
            row.EmbeddingModel,
            row.IndexProfile,
            row.IsOutdated,
            row.ErrorMessage,
            new DateTimeOffset(DateTime.SpecifyKind(row.CreatedAtUtc, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(row.UpdatedAtUtc, DateTimeKind.Utc)),
            row.Version,
            extractedFields,
            revisionHistory);
    }
}
