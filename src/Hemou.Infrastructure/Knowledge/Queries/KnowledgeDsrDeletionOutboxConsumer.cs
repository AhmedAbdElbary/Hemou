using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Npgsql;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class KnowledgeDsrDeletionOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IDbSession dbSession,
    IRetrievalDsrRedactor retrievalDsrRedactor,
    IDocumentTypeRegistry documentTypeRegistry,
    IDataSubjectDeletionStepTracker? stepTracker = null,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheEpochStore? cacheEpochStore = null) : IOutboxConsumer
{
    private const string StepName = "knowledge_retrieval";
    private const string RedactedMarker = "[REDACTED]";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] DefaultPiiFields =
    [
        "drawn_by",
        "checked_by",
        "approved_by",
        "inspector_name"
    ];

    public string ConsumerName => "knowledge-retrieval-dsr-deletion";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!string.Equals(message.EventType, UserDataDeletionRequestedV1.EventTypeName, StringComparison.Ordinal))
            return;

        var evt = JsonSerializer.Deserialize<UserDataDeletionRequestedV1>(message.PayloadJson, JsonOptions)
            ?? throw new InvalidOperationException("Failed to deserialize UserDataDeletionRequestedV1 payload.");

        var piiFields = LoadPiiFieldNames();
        var pseudonym = Pseudonymize(evt.SubjectId);
        var aliases = evt.SubjectAliases ?? [];
        var matchTerms = BuildMatchTerms(evt.SubjectId, aliases);
        var likePatterns = matchTerms.Select(t => $"%{EscapeLike(t)}%").ToArray();
        var subjectPrincipals = DataSubjectPrincipals.ForSubject(evt.SubjectId);

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);
        dbSession.Attach((NpgsqlConnection)conn, (NpgsqlTransaction)tx);
        try
        {
            const string dedupeSql = """
                INSERT INTO hemou_meta.outbox_consumer_dedupe (consumer_name, event_id)
                VALUES (@ConsumerName, @EventId)
                ON CONFLICT (consumer_name, event_id) DO NOTHING;
                """;

            var inserted = await conn.ExecuteAsync(new CommandDefinition(
                dedupeSql,
                new { ConsumerName, message.EventId },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (inserted == 0)
            {
                await tx.CommitAsync(cancellationToken);
                return;
            }

            const string affectedDocsSql = """
                SELECT DISTINCT doc_id FROM (
                    SELECT document_id AS doc_id
                    FROM knowledge.extracted_fields
                    WHERE (is_personal_data = true AND (
                               EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE value ILIKE p ESCAPE '\')
                            OR EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE normalized_value ILIKE p ESCAPE '\')
                          ))
                       OR corrected_by = ANY(@SubjectPrincipals)
                    UNION
                    SELECT id AS doc_id
                    FROM knowledge.documents
                    WHERE acl_overridden_by = ANY(@SubjectPrincipals)
                       OR allowed_principals && @SubjectPrincipals
                       OR EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE metadata::text ILIKE p ESCAPE '\')
                ) AS affected;
                """;

            var affectedDocIds = (await conn.QueryAsync<Guid>(new CommandDefinition(
                affectedDocsSql,
                new { SubjectPrincipals = subjectPrincipals, LikePatterns = likePatterns },
                transaction: tx,
                cancellationToken: cancellationToken))).ToArray();

            const string redactExtractedFieldsSql = """
                UPDATE knowledge.extracted_fields
                SET value = CASE
                        WHEN is_personal_data = true AND EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE value ILIKE p ESCAPE '\') THEN @RedactedMarker
                        ELSE value
                    END,
                    normalized_value = CASE
                        WHEN is_personal_data = true AND normalized_value IS NOT NULL AND EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE normalized_value ILIKE p ESCAPE '\') THEN @RedactedMarker
                        ELSE normalized_value
                    END,
                    corrected_by = CASE
                        WHEN corrected_by = ANY(@SubjectPrincipals) THEN @Pseudonym
                        ELSE corrected_by
                    END,
                    updated_at = now()
                WHERE (is_personal_data = true AND (
                           EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE value ILIKE p ESCAPE '\')
                        OR EXISTS (SELECT 1 FROM unnest(@LikePatterns) AS p WHERE normalized_value ILIKE p ESCAPE '\')
                      ))
                   OR corrected_by = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                redactExtractedFieldsSql,
                new { SubjectPrincipals = subjectPrincipals, LikePatterns = likePatterns, RedactedMarker, Pseudonym = pseudonym },
                transaction: tx,
                cancellationToken: cancellationToken));

            const string redactReviewItemsSql = """
                UPDATE knowledge.review_items
                SET reviewer = @Pseudonym
                WHERE reviewer = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                redactReviewItemsSql,
                new { SubjectPrincipals = subjectPrincipals, Pseudonym = pseudonym },
                transaction: tx,
                cancellationToken: cancellationToken));

            const string redactJobsSql = """
                UPDATE knowledge.ingestion_jobs
                SET created_by = @Pseudonym
                WHERE created_by = ANY(@SubjectPrincipals);
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                redactJobsSql,
                new { SubjectPrincipals = subjectPrincipals, Pseudonym = pseudonym },
                transaction: tx,
                cancellationToken: cancellationToken));

            if (affectedDocIds.Length > 0)
            {
                const string selectDocsSql = """
                    SELECT id AS Id, metadata::text AS MetadataJson
                    FROM knowledge.documents
                    WHERE id = ANY(@DocumentIds);
                    """;

                var docRows = await conn.QueryAsync<(Guid Id, string MetadataJson)>(new CommandDefinition(
                    selectDocsSql,
                    new { DocumentIds = affectedDocIds },
                    transaction: tx,
                    cancellationToken: cancellationToken));

                foreach (var doc in docRows)
                {
                    var updatedMetadata = RedactMetadataJson(doc.MetadataJson, piiFields, matchTerms);
                    if (!string.Equals(updatedMetadata, doc.MetadataJson, StringComparison.Ordinal))
                    {
                        await conn.ExecuteAsync(new CommandDefinition(
                            """
                            UPDATE knowledge.documents
                            SET metadata = CAST(@MetadataJson AS jsonb),
                                updated_at = now()
                            WHERE id = @Id;
                            """,
                            new { doc.Id, MetadataJson = updatedMetadata },
                            transaction: tx,
                            cancellationToken: cancellationToken));
                    }
                }

                const string redactDocPrincipalsSql = """
                    UPDATE knowledge.documents
                    SET acl_overridden_by = CASE WHEN acl_overridden_by = ANY(@SubjectPrincipals) THEN @Pseudonym ELSE acl_overridden_by END,
                        allowed_principals = CASE
                            WHEN allowed_principals && @SubjectPrincipals THEN COALESCE(
                                NULLIF(
                                    ARRAY(
                                        SELECT u.p
                                        FROM unnest(allowed_principals) WITH ORDINALITY AS u(p, o)
                                        WHERE NOT (u.p = ANY(@SubjectPrincipals))
                                        ORDER BY u.o),
                                    '{}'::text[]),
                                ARRAY[@Pseudonym::text])
                            ELSE allowed_principals
                        END,
                        updated_at = now()
                    WHERE id = ANY(@DocumentIds)
                      AND (acl_overridden_by = ANY(@SubjectPrincipals) OR allowed_principals && @SubjectPrincipals);
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    redactDocPrincipalsSql,
                    new { DocumentIds = affectedDocIds, SubjectPrincipals = subjectPrincipals, Pseudonym = pseudonym },
                    transaction: tx,
                    cancellationToken: cancellationToken));
            }

            // Decision X1: atomically redact Retrieval projections in the same transaction.
            await retrievalDsrRedactor.RedactPersonalDataAsync(
                affectedDocIds,
                piiFields,
                evt.SubjectId,
                aliases,
                pseudonym,
                cancellationToken);

            if (stepTracker is not null)
                await stepTracker.MarkStepCompletedAsync(evt.RequestId, StepName, cancellationToken);
            if (cacheEpochStore is not null)
            {
                await cacheEpochStore.AdvanceEpochAndNotifyAsync(
                    (NpgsqlConnection)conn,
                    (NpgsqlTransaction)tx,
                    "dsr-deletion",
                    cancellationToken);
            }
            await tx.CommitAsync(cancellationToken);

            // Cached retrieval answers may still contain pre-redaction content.
            retrievalCache?.InvalidateAll();
        }
        finally
        {
            dbSession.Clear();
        }
    }

    private HashSet<string> LoadPiiFieldNames()
    {
        var fields = new HashSet<string>(DefaultPiiFields, StringComparer.OrdinalIgnoreCase);
        foreach (var docType in documentTypeRegistry.GetAllTypes())
        {
            foreach (var field in docType.FieldSchemas)
            {
                if (field.IsPersonalData && !string.IsNullOrWhiteSpace(field.Name))
                    fields.Add(field.Name.Trim());
            }
        }

        return fields;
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

    private static string Pseudonymize(string subjectId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(subjectId));
        return $"dsr-erased:{Convert.ToHexString(hash)[..12].ToLowerInvariant()}";
    }
}
