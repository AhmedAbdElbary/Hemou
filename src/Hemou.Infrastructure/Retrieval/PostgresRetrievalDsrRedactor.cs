using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresRetrievalDsrRedactor(IDbSession dbSession) : IRetrievalDsrRedactor
{
    private const string RedactedMarker = "[REDACTED]";
    private const string RemainingPrincipalsSql = """
        COALESCE(
            NULLIF(
                ARRAY(
                    SELECT u.p
                    FROM unnest(allowed_principals) WITH ORDINALITY AS u(p, o)
                    WHERE NOT (u.p = ANY(@SubjectPrincipals))
                    ORDER BY u.o),
                '{}'::text[]),
            ARRAY[@Pseudonym::text])
        """;

    private const string UpdateMetadataAclSql =
        "UPDATE retrieval.document_metadata SET allowed_principals = " + RemainingPrincipalsSql +
        ", updated_at = now() WHERE allowed_principals && @SubjectPrincipals;";

    private const string UpdateChunkAclSql =
        "UPDATE retrieval.chunks SET allowed_principals = " + RemainingPrincipalsSql +
        " WHERE allowed_principals && @SubjectPrincipals;";

    public async Task RedactPersonalDataAsync(
        IReadOnlyCollection<Guid> affectedDocumentIds,
        IReadOnlyCollection<string> piiFieldNames,
        string subjectId,
        IReadOnlyCollection<string> subjectAliases,
        string pseudonym,
        CancellationToken cancellationToken = default)
    {
        var conn = dbSession.Connection
            ?? throw new InvalidOperationException("IRetrievalDsrRedactor requires an active IDbSession connection.");
        var tx = dbSession.Transaction
            ?? throw new InvalidOperationException("IRetrievalDsrRedactor requires an active IDbSession transaction.");

        var piiSet = new HashSet<string>(piiFieldNames, StringComparer.OrdinalIgnoreCase);
        var matchTerms = BuildMatchTerms(subjectId, subjectAliases);

        if (affectedDocumentIds.Count > 0)
        {
            var docIds = affectedDocumentIds.ToArray();

            const string selectMetadataSql = """
                SELECT document_id AS DocumentId, metadata::text AS MetadataJson
                FROM retrieval.document_metadata
                WHERE document_id = ANY(@DocumentIds);
                """;

            var metaRows = await conn.QueryAsync<(Guid DocumentId, string MetadataJson)>(new CommandDefinition(
                selectMetadataSql,
                new { DocumentIds = docIds },
                transaction: tx,
                cancellationToken: cancellationToken));

            foreach (var row in metaRows)
            {
                var updated = RedactMetadataJson(row.MetadataJson, piiSet, matchTerms);
                if (!string.Equals(updated, row.MetadataJson, StringComparison.Ordinal))
                {
                    await conn.ExecuteAsync(new CommandDefinition(
                        """
                        UPDATE retrieval.document_metadata
                        SET metadata = CAST(@MetadataJson AS jsonb),
                            updated_at = now()
                        WHERE document_id = @DocumentId;
                        """,
                        new { row.DocumentId, MetadataJson = updated },
                        transaction: tx,
                        cancellationToken: cancellationToken));
                }
            }
        }

        // Remove direct ACL grants for both raw and canonical subject principals; keep a deny-all pseudonym when nothing remains.
        var subjectPrincipals = DataSubjectPrincipals.ForSubject(subjectId);
        foreach (var updateAclSql in new[] { UpdateMetadataAclSql, UpdateChunkAclSql })
        {
            await conn.ExecuteAsync(new CommandDefinition(
                updateAclSql,
                new { SubjectPrincipals = subjectPrincipals, Pseudonym = pseudonym },
                transaction: tx,
                cancellationToken: cancellationToken));
        }

        // Redact subject identity and aliases from chunk content (tsv is a STORED generated column and updates automatically).
        var likePatterns = matchTerms.Select(t => $"%{EscapeLike(t)}%").ToArray();
        const string selectChunksSql = """
            SELECT id AS Id, content AS Content
            FROM retrieval.chunks
            WHERE EXISTS (
                SELECT 1
                FROM unnest(@LikePatterns) AS pattern
                WHERE content ILIKE pattern ESCAPE '\'
            );
            """;

        var chunkRows = await conn.QueryAsync<(Guid Id, string Content)>(new CommandDefinition(
            selectChunksSql,
            new { LikePatterns = likePatterns },
            transaction: tx,
            cancellationToken: cancellationToken));

        var regexes = matchTerms
            .Select(t => new Regex(Regex.Escape(t), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            .ToArray();

        foreach (var chunk in chunkRows)
        {
            var redactedContent = chunk.Content;
            foreach (var regex in regexes)
                redactedContent = regex.Replace(redactedContent, RedactedMarker);

            if (!string.Equals(redactedContent, chunk.Content, StringComparison.Ordinal))
            {
                await conn.ExecuteAsync(new CommandDefinition(
                    "UPDATE retrieval.chunks SET content = @Content WHERE id = @Id;",
                    new { chunk.Id, Content = redactedContent },
                    transaction: tx,
                    cancellationToken: cancellationToken));
            }
        }
    }

    private static string[] BuildMatchTerms(string subjectId, IReadOnlyCollection<string> subjectAliases)
    {
        var terms = new List<string> { subjectId.Trim() };
        foreach (var alias in subjectAliases)
        {
            if (string.IsNullOrWhiteSpace(alias))
                continue;
            var trimmed = alias.Trim();
            if (trimmed.Length >= 3)
                terms.Add(trimmed);
        }

        return terms
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(t => t.Length)
            .ToArray();
    }

    private static string RedactMetadataJson(string metadataJson, HashSet<string> piiFields, string[] matchTerms)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(metadataJson);
        }
        catch (JsonException)
        {
            return metadataJson;
        }

        if (root is not JsonObject obj)
            return metadataJson;

        var changed = false;
        foreach (var prop in obj.ToList())
        {
            if (prop.Value is null || !piiFields.Contains(prop.Key))
                continue;

            if (prop.Value is JsonValue val && val.TryGetValue<string>(out var str) &&
                matchTerms.Any(t => str.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                obj[prop.Key] = JsonValue.Create(RedactedMarker);
                changed = true;
            }
            else if (prop.Value is JsonArray arr)
            {
                for (var i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is JsonValue item && item.TryGetValue<string>(out var itemStr) &&
                        matchTerms.Any(t => itemStr.Contains(t, StringComparison.OrdinalIgnoreCase)))
                    {
                        arr[i] = JsonValue.Create(RedactedMarker);
                        changed = true;
                    }
                }
            }
        }

        return changed ? obj.ToJsonString() : metadataJson;
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
             .Replace("%", @"\%", StringComparison.Ordinal)
             .Replace("_", @"\_", StringComparison.Ordinal);
}
