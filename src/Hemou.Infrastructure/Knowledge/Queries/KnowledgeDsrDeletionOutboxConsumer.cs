using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Hemou.Infrastructure.Knowledge.Queries;

public sealed class KnowledgeDsrDeletionOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IDbSession dbSession,
    IRetrievalDsrRedactor retrievalDsrRedactor,
    IDataSubjectDeletionStepTracker stepTracker,
    IConfiguration? configuration = null) : IOutboxConsumer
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
        var likePattern = $"%{EscapeLike(evt.SubjectId)}%";

        await using (var conn = await connectionFactory.OpenConnectionAsync(cancellationToken))
        await using (var tx = await conn.BeginTransactionAsync(cancellationToken))
        {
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
                        WHERE (is_personal_data = true AND (value ILIKE @LikePattern ESCAPE '\' OR normalized_value ILIKE @LikePattern ESCAPE '\'))
                           OR corrected_by = @SubjectId
                        UNION
                        SELECT id AS doc_id
                        FROM knowledge.documents
                        WHERE acl_overridden_by = @SubjectId
                           OR @SubjectId = ANY(allowed_principals)
                           OR metadata::text ILIKE @LikePattern ESCAPE '\'
                    ) AS affected;
                    """;

                var affectedDocIds = (await conn.QueryAsync<Guid>(new CommandDefinition(
                    affectedDocsSql,
                    new { evt.SubjectId, LikePattern = likePattern },
                    transaction: tx,
                    cancellationToken: cancellationToken))).ToArray();

                const string redactExtractedFieldsSql = """
                    UPDATE knowledge.extracted_fields
                    SET value = CASE
                            WHEN is_personal_data = true AND value ILIKE @LikePattern ESCAPE '\' THEN @RedactedMarker
                            ELSE value
                        END,
                        normalized_value = CASE
                            WHEN is_personal_data = true AND normalized_value IS NOT NULL AND normalized_value ILIKE @LikePattern ESCAPE '\' THEN @RedactedMarker
                            ELSE normalized_value
                        END,
                        corrected_by = CASE
                            WHEN corrected_by = @SubjectId THEN @Pseudonym
                            ELSE corrected_by
                        END,
                        updated_at = now()
                    WHERE (is_personal_data = true AND (value ILIKE @LikePattern ESCAPE '\' OR normalized_value ILIKE @LikePattern ESCAPE '\'))
                       OR corrected_by = @SubjectId;
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    redactExtractedFieldsSql,
                    new { evt.SubjectId, LikePattern = likePattern, RedactedMarker, Pseudonym = pseudonym },
                    transaction: tx,
                    cancellationToken: cancellationToken));

                const string redactReviewItemsSql = """
                    UPDATE knowledge.review_items
                    SET reviewer = @Pseudonym
                    WHERE reviewer = @SubjectId;
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    redactReviewItemsSql,
                    new { evt.SubjectId, Pseudonym = pseudonym },
                    transaction: tx,
                    cancellationToken: cancellationToken));

                const string redactJobsSql = """
                    UPDATE knowledge.ingestion_jobs
                    SET created_by = @Pseudonym
                    WHERE created_by = @SubjectId;
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    redactJobsSql,
                    new { evt.SubjectId, Pseudonym = pseudonym },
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
                        var updatedMetadata = RedactMetadataJson(doc.MetadataJson, piiFields, evt.SubjectId);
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
                        SET acl_overridden_by = CASE WHEN acl_overridden_by = @SubjectId THEN @Pseudonym ELSE acl_overridden_by END,
                            allowed_principals = CASE WHEN @SubjectId = ANY(allowed_principals) THEN array_replace(allowed_principals, @SubjectId, @Pseudonym) ELSE allowed_principals END,
                            updated_at = now()
                        WHERE id = ANY(@DocumentIds)
                          AND (acl_overridden_by = @SubjectId OR @SubjectId = ANY(allowed_principals));
                        """;

                    await conn.ExecuteAsync(new CommandDefinition(
                        redactDocPrincipalsSql,
                        new { DocumentIds = affectedDocIds, evt.SubjectId, Pseudonym = pseudonym },
                        transaction: tx,
                        cancellationToken: cancellationToken));
                }

                // Decision X1: atomically redact Retrieval projections in the same transaction.
                await retrievalDsrRedactor.RedactPersonalDataAsync(
                    affectedDocIds,
                    piiFields,
                    evt.SubjectId,
                    pseudonym,
                    cancellationToken);

                await tx.CommitAsync(cancellationToken);
            }
            finally
            {
                dbSession.Clear();
            }
        }

        await stepTracker.MarkStepCompletedAsync(evt.RequestId, StepName, cancellationToken);
    }

    private HashSet<string> LoadPiiFieldNames()
    {
        var fields = new HashSet<string>(DefaultPiiFields, StringComparer.OrdinalIgnoreCase);
        if (configuration is null)
            return fields;

        var docTypesSection = configuration.GetSection("Hemou:DocumentIntelligence:Types");
        foreach (var docType in docTypesSection.GetChildren())
        {
            foreach (var field in docType.GetSection("FieldSchemas").GetChildren())
            {
                if (field.GetValue<bool>("IsPersonalData"))
                {
                    var name = field.GetValue<string>("Name");
                    if (!string.IsNullOrWhiteSpace(name))
                        fields.Add(name.Trim());
                }
            }
        }

        return fields;
    }

    private static string RedactMetadataJson(string metadataJson, HashSet<string> piiFields, string subjectId)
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
                str.Contains(subjectId, StringComparison.OrdinalIgnoreCase))
            {
                obj[prop.Key] = JsonValue.Create(RedactedMarker);
                changed = true;
            }
            else if (prop.Value is JsonArray arr)
            {
                for (var i = 0; i < arr.Count; i++)
                {
                    if (arr[i] is JsonValue item && item.TryGetValue<string>(out var itemStr) &&
                        itemStr.Contains(subjectId, StringComparison.OrdinalIgnoreCase))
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
