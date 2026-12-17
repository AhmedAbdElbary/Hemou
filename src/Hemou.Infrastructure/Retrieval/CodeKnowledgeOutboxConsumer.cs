using System.Data.Common;
using System.Text.Json;
using Dapper;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Backplane;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace Hemou.Infrastructure.Retrieval;

public sealed class CodeKnowledgeOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IBatchEmbeddingService? embeddingService = null,
    IIndexProfileProvider? profileProvider = null,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheEpochStore? cacheEpochStore = null) : IOutboxConsumer
{
    private const string CodeSourceContext = "code";
    private const string CodeIndexProfile = "code";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ConsumerName => "retrieval-code-knowledge";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.EventType is not (
            RepositoryAclChangedV1.EventTypeName or
            CodeUnitRemovedV1.EventTypeName or
            CodeUnitIndexedV1.EventTypeName))
        {
            return;
        }

        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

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

        switch (message.EventType)
        {
            case RepositoryAclChangedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<RepositoryAclChangedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize RepositoryAclChangedV1 payload.");

                var (applied, _) = await ApplyRepositoryAclAsync(
                    conn,
                    tx,
                    evt.RepositoryId,
                    evt.AclVersion,
                    evt.AllowedPrincipals,
                    cancellationToken);

                if (applied && evt.CodeUnitIds.Count > 0 && evt.AllowedPrincipals.Count > 0)
                {
                    const string updateAclSql = """
                        UPDATE retrieval.chunks
                        SET allowed_principals = @AllowedPrincipals
                        WHERE source_context = @SourceContext
                          AND source_entity_id = ANY(@SourceEntityIds);
                        """;

                    await conn.ExecuteAsync(new CommandDefinition(
                        updateAclSql,
                        new
                        {
                            SourceContext = CodeSourceContext,
                            SourceEntityIds = evt.CodeUnitIds.ToArray(),
                            AllowedPrincipals = evt.AllowedPrincipals.ToArray()
                        },
                        transaction: tx,
                        cancellationToken: cancellationToken));
                }

                break;
            }
            case CodeUnitRemovedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<CodeUnitRemovedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize CodeUnitRemovedV1 payload.");

                const string deleteSql = """
                    DELETE FROM retrieval.chunks
                    WHERE source_context = @SourceContext
                      AND source_entity_id = @SourceEntityId;
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    deleteSql,
                    new
                    {
                        SourceContext = CodeSourceContext,
                        SourceEntityId = evt.CodeUnitId
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));
                break;
            }
            case CodeUnitIndexedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<CodeUnitIndexedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize CodeUnitIndexedV1 payload.");

                const string deleteExistingSql = """
                    DELETE FROM retrieval.chunks
                    WHERE source_context = @SourceContext
                      AND source_entity_id = @SourceEntityId;
                    """;

                await conn.ExecuteAsync(new CommandDefinition(
                    deleteExistingSql,
                    new
                    {
                        SourceContext = CodeSourceContext,
                        SourceEntityId = evt.CodeUnitId
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));

                // A delayed CodeUnitIndexedV1 must never downgrade chunks below the latest applied repository ACL.
                var (_, principalsArray) = await ApplyRepositoryAclAsync(
                    conn,
                    tx,
                    evt.RepositoryId,
                    evt.AclVersion,
                    evt.AllowedPrincipals,
                    cancellationToken);

                if (evt.Chunks is { Count: > 0 } &&
                    principalsArray.Length > 0 &&
                    embeddingService is not null &&
                    profileProvider is not null)
                {
                    var profile = profileProvider.Get(CodeIndexProfile);
                    var texts = evt.Chunks.Select(c => c.Content).ToArray();
                    var embedResult = await embeddingService.EmbedAsync(texts, CodeIndexProfile, cancellationToken);

                    for (var i = 0; i < evt.Chunks.Count; i++)
                    {
                        var chunk = evt.Chunks[i];
                        var vector = embedResult.Vectors[i];

                        if (vector.Length != profile.EmbeddingDimensions)
                        {
                            throw new EmbeddingDimensionMismatchException(
                                profile.Name,
                                profile.EmbeddingDimensions,
                                vector.Length);
                        }

                        var locator = new ChunkLocator(
                            StartLine: chunk.StartLine,
                            EndLine: chunk.EndLine,
                            SectionPath: chunk.SymbolName);

                        var codeLocatorPayload = new StoredCodeLocator(
                            evt.RepositoryName,
                            evt.RelativePath,
                            evt.CommitSha,
                            chunk.StartLine,
                            chunk.EndLine,
                            chunk.SymbolName);

                        await using var cmd = new NpgsqlCommand(
                            """
                            INSERT INTO retrieval.chunks
                                (id, document_id, source_context, source_entity_id, code_locator, ordinal, content, locator, embedding, embedding_model, fts_config, allowed_principals, document_type, is_current_revision, index_profile, token_count)
                            VALUES
                                (@id, NULL, @source_context, @source_entity_id, @code_locator, @ordinal, @content, @locator, @embedding, @embedding_model, CAST(@fts_config AS regconfig), @allowed_principals, @document_type, true, @index_profile, @token_count);
                            """,
                            (NpgsqlConnection)conn,
                            (NpgsqlTransaction)tx);

                        cmd.Parameters.AddWithValue("id", Guid.NewGuid());
                        cmd.Parameters.AddWithValue("source_context", CodeSourceContext);
                        cmd.Parameters.AddWithValue("source_entity_id", evt.CodeUnitId);
                        cmd.Parameters.Add(new NpgsqlParameter("code_locator", NpgsqlDbType.Jsonb)
                        {
                            Value = JsonSerializer.Serialize(codeLocatorPayload, JsonOptions)
                        });
                        cmd.Parameters.AddWithValue("ordinal", chunk.Ordinal);
                        cmd.Parameters.AddWithValue("content", chunk.Content);
                        cmd.Parameters.Add(new NpgsqlParameter("locator", NpgsqlDbType.Jsonb)
                        {
                            Value = JsonSerializer.Serialize(locator, JsonOptions)
                        });
                        cmd.Parameters.AddWithValue("embedding", new Vector(vector));
                        cmd.Parameters.AddWithValue("embedding_model", profile.EmbeddingModel);
                        cmd.Parameters.AddWithValue("fts_config", profile.FullTextConfig);
                        cmd.Parameters.Add(new NpgsqlParameter("allowed_principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
                        {
                            Value = principalsArray
                        });
                        cmd.Parameters.AddWithValue("document_type", evt.Language);
                        cmd.Parameters.AddWithValue("index_profile", CodeIndexProfile);
                        cmd.Parameters.AddWithValue("token_count", chunk.TokenCount);

                        await cmd.ExecuteNonQueryAsync(cancellationToken);
                    }
                }

                break;
            }
        }

        if (cacheEpochStore is not null)
        {
            await cacheEpochStore.AdvanceEpochAndNotifyAsync(
                (NpgsqlConnection)conn,
                (NpgsqlTransaction)tx,
                "code-knowledge",
                cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        retrievalCache?.InvalidateAll();
    }

    private static async Task<(bool Applied, string[] EffectivePrincipals)> ApplyRepositoryAclAsync(
        DbConnection conn,
        DbTransaction tx,
        Guid repositoryId,
        long aclVersion,
        IReadOnlyList<string> allowedPrincipals,
        CancellationToken cancellationToken)
    {
        const string upsertSql = """
            INSERT INTO retrieval.code_repository_acls (repository_id, acl_version, allowed_principals, updated_at)
            VALUES (@RepositoryId, @AclVersion, @AllowedPrincipals, now())
            ON CONFLICT (repository_id) DO UPDATE
            SET acl_version = EXCLUDED.acl_version,
                allowed_principals = EXCLUDED.allowed_principals,
                updated_at = now()
            WHERE retrieval.code_repository_acls.acl_version < EXCLUDED.acl_version;
            """;

        const string selectSql = """
            SELECT acl_version, allowed_principals
            FROM retrieval.code_repository_acls
            WHERE repository_id = @RepositoryId
            FOR UPDATE;
            """;

        var applied = await conn.ExecuteAsync(new CommandDefinition(
            upsertSql,
            new { RepositoryId = repositoryId, AclVersion = aclVersion, AllowedPrincipals = allowedPrincipals.ToArray() },
            transaction: tx,
            cancellationToken: cancellationToken)) > 0;

        var current = await conn.QuerySingleAsync<(long AclVersion, string[] AllowedPrincipals)>(new CommandDefinition(
            selectSql,
            new { RepositoryId = repositoryId },
            transaction: tx,
            cancellationToken: cancellationToken));

        return (applied, current.AllowedPrincipals);
    }
}
