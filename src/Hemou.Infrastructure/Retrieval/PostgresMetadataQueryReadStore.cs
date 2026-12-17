using System.Globalization;
using System.Text;
using System.Text.Json;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Npgsql;
using NpgsqlTypes;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresMetadataQueryReadStore(NpgsqlDataSource dataSource) : IMetadataQueryReadStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<StructuredMetadataRowDto>> QueryAsync(
        StructuredMetadataReadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CallerPrincipals.Count == 0 || request.MaxRows <= 0)
            return [];

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);

        var sql = new StringBuilder(
            """
            SELECT
                m.document_id,
                m.title,
                m.document_type,
                m.revision_label,
                m.is_current_revision,
                m.source,
                m.metadata::text AS metadata_json
            FROM retrieval.document_metadata m
            WHERE m.allowed_principals && @principals
            """);

        if (!request.IncludeSuperseded)
            sql.Append("\n  AND m.is_current_revision = true");

        if (!string.IsNullOrWhiteSpace(request.DocumentType))
            sql.Append("\n  AND m.document_type = @document_type");

        if (!string.IsNullOrWhiteSpace(request.Source))
            sql.Append("\n  AND m.source = @source");

        for (var i = 0; i < request.Predicates.Count; i++)
            AppendPredicateSql(sql, request.Predicates[i], i);

        sql.Append("\nORDER BY m.document_type ASC, m.title ASC, m.document_id ASC\nLIMIT @max_rows;");

        var rows = new List<(Guid DocumentId, string Title, string DocumentType, string? RevisionLabel, bool IsCurrentRevision, string Source, IReadOnlyDictionary<string, string> Metadata)>();

        await using (var cmd = new NpgsqlCommand(sql.ToString(), conn))
        {
            cmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
            {
                Value = request.CallerPrincipals.ToArray()
            });

            if (!string.IsNullOrWhiteSpace(request.DocumentType))
                cmd.Parameters.AddWithValue("document_type", request.DocumentType);

            if (!string.IsNullOrWhiteSpace(request.Source))
                cmd.Parameters.AddWithValue("source", request.Source);

            cmd.Parameters.AddWithValue("max_rows", request.MaxRows);
            AddPredicateParameters(cmd, request.Predicates, request.ReferenceDate);

            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var docId = reader.GetGuid(0);
                var title = reader.GetString(1);
                var docType = reader.GetString(2);
                var rev = reader.IsDBNull(3) ? null : reader.GetString(3);
                var isCurrent = reader.GetBoolean(4);
                var source = reader.GetString(5);
                var metaJson = reader.GetString(6);
                var meta = JsonSerializer.Deserialize<Dictionary<string, string>>(metaJson, JsonOptions)
                    ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                rows.Add((docId, title, docType, rev, isCurrent, source, meta));
            }
        }

        if (rows.Count == 0)
            return [];

        var docIds = rows.Select(r => r.DocumentId).ToArray();
        var evidenceByDoc = new Dictionary<Guid, List<StructuredEvidenceDto>>();

        await using (var chunkCmd = new NpgsqlCommand(
            """
            SELECT c.id, c.document_id, c.ordinal, c.content, c.locator::text
            FROM retrieval.chunks c
            WHERE c.document_id = ANY(@doc_ids)
              AND c.allowed_principals && @principals
            ORDER BY c.document_id ASC, c.ordinal ASC;
            """,
            conn))
        {
            chunkCmd.Parameters.Add(new NpgsqlParameter("doc_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid) { Value = docIds });
            chunkCmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = request.CallerPrincipals.ToArray() });

            await using var reader = await chunkCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var chunkId = reader.GetGuid(0);
                var docId = reader.GetGuid(1);
                var ordinal = reader.GetInt32(2);
                var content = reader.GetString(3);
                var locatorJson = reader.GetString(4);
                var locator = JsonSerializer.Deserialize<ChunkLocatorDto>(locatorJson, JsonOptions) ?? new ChunkLocatorDto();

                if (!evidenceByDoc.TryGetValue(docId, out var list))
                {
                    list = [];
                    evidenceByDoc[docId] = list;
                }

                list.Add(new StructuredEvidenceDto(chunkId, docId, ordinal, content, locator));
            }
        }

        return rows.Select(r => new StructuredMetadataRowDto(
            r.DocumentId,
            r.Title,
            r.DocumentType,
            r.RevisionLabel,
            r.IsCurrentRevision,
            r.Source,
            r.Metadata,
            evidenceByDoc.TryGetValue(r.DocumentId, out var ev) ? ev : []))
            .ToArray();
    }

    private static void AppendPredicateSql(StringBuilder sql, MetadataFilterPredicate predicate, int index)
    {
        var fieldParam = $"@field_{index}";
        var valParam = $"@val_{index}";

        switch (predicate.FieldType)
        {
            case MetadataFieldType.Date when predicate.Operator == MetadataFilterOperator.WithinDays:
                sql.Append(CultureInfo.InvariantCulture,
                    $$"""

                      AND (m.metadata ->> {{fieldParam}}) ~ '^\d{4}-\d{2}-\d{2}$'
                      AND (m.metadata ->> {{fieldParam}})::date >= @ref_date_{{index}}
                      AND (m.metadata ->> {{fieldParam}})::date <= @end_date_{{index}}
                    """);
                break;
            case MetadataFieldType.Date:
                var dateOp = SqlComparisonOperator(predicate.Operator);
                sql.Append(CultureInfo.InvariantCulture,
                    $$"""

                      AND (m.metadata ->> {{fieldParam}}) ~ '^\d{4}-\d{2}-\d{2}$'
                      AND (m.metadata ->> {{fieldParam}})::date {{dateOp}} {{valParam}}::date
                    """);
                break;
            case MetadataFieldType.Number:
                var numOp = SqlComparisonOperator(predicate.Operator);
                sql.Append(CultureInfo.InvariantCulture,
                    $"""

                      AND (m.metadata ->> {fieldParam}) ~ '^-?\d+(\.\d+)?$'
                      AND (m.metadata ->> {fieldParam})::numeric {numOp} {valParam}::numeric
                    """);
                break;
            default:
                if (predicate.Operator == MetadataFilterOperator.Contains)
                {
                    sql.Append(CultureInfo.InvariantCulture,
                        $"\n  AND (m.metadata ->> {fieldParam}) ILIKE {valParam} ESCAPE '\\'");
                }
                else
                {
                    sql.Append(CultureInfo.InvariantCulture,
                        $"\n  AND (m.metadata ->> {fieldParam}) = {valParam}");
                }
                break;
        }
    }

    private static void AddPredicateParameters(
        NpgsqlCommand cmd,
        IReadOnlyList<MetadataFilterPredicate> predicates,
        DateOnly referenceDate)
    {
        for (var i = 0; i < predicates.Count; i++)
        {
            var p = predicates[i];
            cmd.Parameters.AddWithValue($"field_{i}", p.FieldName);

            if (p.Operator == MetadataFilterOperator.WithinDays)
            {
                var days = int.Parse(p.Value, CultureInfo.InvariantCulture);
                cmd.Parameters.Add(new NpgsqlParameter($"ref_date_{i}", NpgsqlDbType.Date) { Value = referenceDate.ToDateTime(TimeOnly.MinValue) });
                cmd.Parameters.Add(new NpgsqlParameter($"end_date_{i}", NpgsqlDbType.Date) { Value = referenceDate.AddDays(days).ToDateTime(TimeOnly.MinValue) });
            }
            else if (p.FieldType == MetadataFieldType.Date)
            {
                var date = DateOnly.ParseExact(p.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
                cmd.Parameters.Add(new NpgsqlParameter($"val_{i}", NpgsqlDbType.Date) { Value = date.ToDateTime(TimeOnly.MinValue) });
            }
            else if (p.FieldType == MetadataFieldType.Number)
            {
                var num = decimal.Parse(p.Value, NumberStyles.Number, CultureInfo.InvariantCulture);
                cmd.Parameters.AddWithValue($"val_{i}", num);
            }
            else if (p.Operator == MetadataFilterOperator.Contains)
            {
                var escaped = p.Value.Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("%", "\\%", StringComparison.Ordinal)
                    .Replace("_", "\\_", StringComparison.Ordinal);
                cmd.Parameters.AddWithValue($"val_{i}", $"%{escaped}%");
            }
            else
            {
                cmd.Parameters.AddWithValue($"val_{i}", p.Value);
            }
        }
    }

    private static string SqlComparisonOperator(MetadataFilterOperator op) =>
        op switch
        {
            MetadataFilterOperator.Eq => "=",
            MetadataFilterOperator.Lt => "<",
            MetadataFilterOperator.Lte => "<=",
            MetadataFilterOperator.Gt => ">",
            MetadataFilterOperator.Gte => ">=",
            _ => throw new ArgumentOutOfRangeException(nameof(op))
        };
}
