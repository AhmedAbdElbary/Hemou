using Dapper;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class PostgresKnowledgeDsrReadStore(IDbConnectionFactory connectionFactory)
    : IKnowledgeDsrReadStore
{
    public async Task<IReadOnlyList<DsrDocumentExportDto>> ExportSubjectDataAsync(
        string subjectId,
        CancellationToken cancellationToken = default)
    {
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        var likePattern = $"%{EscapeLike(subjectId)}%";

        const string docsSql = """
            SELECT DISTINCT
                d.id AS Id,
                d.source AS Source,
                d.title AS Title,
                d.file_name AS FileName,
                d.document_type AS DocumentType,
                d.created_at AS CreatedAtUtc
            FROM knowledge.documents d
            LEFT JOIN knowledge.extracted_fields ef ON ef.document_id = d.id
            WHERE d.acl_overridden_by = ANY(@SubjectPrincipals)
               OR d.allowed_principals && @SubjectPrincipals
               OR (ef.is_personal_data = true AND (
                       ef.value ILIKE @LikePattern ESCAPE '\'
                    OR ef.normalized_value ILIKE @LikePattern ESCAPE '\'
                    OR ef.corrected_by = ANY(@SubjectPrincipals)))
            ORDER BY d.created_at ASC;
            """;

        var docs = (await conn.QueryAsync<(Guid Id, string Source, string Title, string FileName, string DocumentType, DateTimeOffset CreatedAtUtc)>(
            new CommandDefinition(docsSql, new { SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId), LikePattern = likePattern }, cancellationToken: cancellationToken))).ToList();

        if (docs.Count == 0)
            return [];

        var docIds = docs.Select(d => d.Id).ToArray();

        const string fieldsSql = """
            SELECT
                document_id AS DocumentId,
                field_name AS FieldName,
                value AS Value,
                normalized_value AS NormalizedValue,
                is_personal_data AS IsPersonalData,
                corrected_by AS CorrectedBy
            FROM knowledge.extracted_fields
            WHERE document_id = ANY(@DocumentIds)
              AND is_personal_data = true
              AND (
                  value ILIKE @LikePattern ESCAPE '\'
                  OR normalized_value ILIKE @LikePattern ESCAPE '\'
                  OR corrected_by = ANY(@SubjectPrincipals)
              )
            ORDER BY field_name ASC;
            """;

        var fields = await conn.QueryAsync<(Guid DocumentId, string FieldName, string Value, string? NormalizedValue, bool IsPersonalData, string? CorrectedBy)>(
            new CommandDefinition(fieldsSql, new { DocumentIds = docIds, SubjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId), LikePattern = likePattern }, cancellationToken: cancellationToken));

        var fieldsByDoc = fields
            .GroupBy(f => f.DocumentId)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<DsrExtractedFieldExportDto>)g.Select(f =>
                    new DsrExtractedFieldExportDto(f.FieldName, f.Value, f.NormalizedValue, f.IsPersonalData, f.CorrectedBy)).ToArray());

        return docs
            .Select(d => new DsrDocumentExportDto(
                d.Id,
                d.Source,
                d.Title,
                d.FileName,
                d.DocumentType,
                d.CreatedAtUtc,
                fieldsByDoc.TryGetValue(d.Id, out var f) ? f : []))
            .ToArray();
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
             .Replace("%", @"\%", StringComparison.Ordinal)
             .Replace("_", @"\_", StringComparison.Ordinal);
}
