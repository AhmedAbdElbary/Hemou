using System.Data.Common;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Hemou.Application.Knowledge.Contracts;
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

/// <summary>
/// Projects API contract integration events into <c>api_specs</c> retrieval chunks (one chunk per operation).
/// Works only from event payloads; the latest applied ACL per contract is tracked in
/// <c>retrieval.api_contract_acls</c> so stale events never overwrite newer ACL state.
/// </summary>
public sealed partial class ApiContractsOutboxConsumer(
    IDbConnectionFactory connectionFactory,
    IBatchEmbeddingService embeddingService,
    IIndexProfileProvider profileProvider,
    ITextTokenCounter tokenCounter,
    IRetrievalCache? retrievalCache = null,
    IRetrievalCacheEpochStore? cacheEpochStore = null) : IOutboxConsumer
{
    private const string ApiContractSourceContext = "api_contract";
    private const string ApiSpecsIndexProfile = "api_specs";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public string ConsumerName => "retrieval-api-contracts";

    public async Task ConsumeAsync(
        OutboxMessageRecord message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.EventType is not (
            ApiContractAclChangedV1.EventTypeName or
            ApiContractRemovedV1.EventTypeName or
            ApiContractIndexedV1.EventTypeName))
        {
            return;
        }

        // Embeddings are computed before the transaction so the per-contract lock is only held for short DB work.
        // A cheap pre-check skips re-embedding replays; the dedupe insert inside the transaction stays authoritative.
        await using var conn = await connectionFactory.OpenConnectionAsync(cancellationToken);

        ApiContractIndexedV1? indexedEvent = null;
        PreparedApiContractChunks? preparedChunks = null;
        if (message.EventType == ApiContractIndexedV1.EventTypeName)
        {
            var alreadyConsumed = await conn.ExecuteScalarAsync<bool>(new CommandDefinition(
                """
                SELECT EXISTS (
                    SELECT 1 FROM hemou_meta.outbox_consumer_dedupe
                    WHERE consumer_name = @ConsumerName AND event_id = @EventId);
                """,
                new { ConsumerName, message.EventId },
                cancellationToken: cancellationToken));
            if (alreadyConsumed)
                return;

            indexedEvent = JsonSerializer.Deserialize<ApiContractIndexedV1>(message.PayloadJson, JsonOptions)
                ?? throw new InvalidOperationException("Failed to deserialize ApiContractIndexedV1 payload.");
            preparedChunks = await PrepareChunksAsync(indexedEvent, cancellationToken);
        }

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
            case ApiContractAclChangedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<ApiContractAclChangedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize ApiContractAclChangedV1 payload.");

                var contractIds = evt.ApiContractIds.Distinct().ToArray();
                await LockContractsAsync(conn, tx, contractIds, cancellationToken);

                var appliedIds = await ApplyContractAclAsync(
                    conn,
                    tx,
                    contractIds,
                    evt.AclVersion,
                    evt.AllowedPrincipals,
                    undelete: false,
                    cancellationToken);

                if (appliedIds.Length == 0)
                    break;

                if (evt.AllowedPrincipals.Count == 0)
                {
                    // Chunks require a non-empty ACL; an empty ACL denies everyone, so drop the projection.
                    await DeleteChunksAsync(conn, tx, appliedIds, cancellationToken);
                    break;
                }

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
                        SourceContext = ApiContractSourceContext,
                        SourceEntityIds = appliedIds,
                        AllowedPrincipals = evt.AllowedPrincipals.ToArray()
                    },
                    transaction: tx,
                    cancellationToken: cancellationToken));
                break;
            }
            case ApiContractRemovedV1.EventTypeName:
            {
                var evt = JsonSerializer.Deserialize<ApiContractRemovedV1>(message.PayloadJson, JsonOptions)
                    ?? throw new InvalidOperationException("Failed to deserialize ApiContractRemovedV1 payload.");

                await LockContractsAsync(conn, tx, [evt.ApiContractId], cancellationToken);

                // The guard row stays as a durable tombstone so a delayed index event can never resurrect content.
                await conn.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO retrieval.api_contract_acls (api_contract_id, acl_version, allowed_principals, is_deleted, updated_at)
                    VALUES (@ApiContractId, @AclVersion, '{}', true, now())
                    ON CONFLICT (api_contract_id) DO UPDATE
                    SET is_deleted = true,
                        acl_version = GREATEST(retrieval.api_contract_acls.acl_version, EXCLUDED.acl_version),
                        allowed_principals = '{}',
                        updated_at = now();
                    """,
                    new { evt.ApiContractId, AclVersion = Math.Max(1, evt.AclVersion) },
                    transaction: tx,
                    cancellationToken: cancellationToken));

                // Deleted after the lock and tombstone, so chunks committed by a concurrent index event are removed too.
                await DeleteChunksAsync(conn, tx, [evt.ApiContractId], cancellationToken);
                break;
            }
            case ApiContractIndexedV1.EventTypeName:
            {
                var evt = indexedEvent!;

                await LockContractsAsync(conn, tx, [evt.ApiContractId], cancellationToken);
                await DeleteChunksAsync(conn, tx, [evt.ApiContractId], cancellationToken);

                // A delayed ApiContractIndexedV1 must never downgrade chunks below the latest applied contract ACL,
                // and only a strictly newer ACL version may lift a removal tombstone.
                await ApplyContractAclAsync(
                    conn,
                    tx,
                    [evt.ApiContractId],
                    evt.AclVersion,
                    evt.AllowedPrincipals,
                    undelete: true,
                    cancellationToken);

                var guard = await conn.QuerySingleAsync<(string[] Principals, bool IsDeleted)>(new CommandDefinition(
                    """
                    SELECT allowed_principals, is_deleted
                    FROM retrieval.api_contract_acls
                    WHERE api_contract_id = @ApiContractId
                    FOR UPDATE;
                    """,
                    new { evt.ApiContractId },
                    transaction: tx,
                    cancellationToken: cancellationToken));

                if (!guard.IsDeleted && preparedChunks is not null && guard.Principals.Length > 0)
                    await InsertChunksAsync((NpgsqlConnection)conn, (NpgsqlTransaction)tx, evt, preparedChunks, guard.Principals, cancellationToken);

                break;
            }
        }

        if (cacheEpochStore is not null)
        {
            await cacheEpochStore.AdvanceEpochAndNotifyAsync(
                (NpgsqlConnection)conn,
                (NpgsqlTransaction)tx,
                "api-contracts",
                cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);
        retrievalCache?.InvalidateAll();
    }

    private async Task InsertChunksAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        ApiContractIndexedV1 evt,
        PreparedApiContractChunks prepared,
        string[] principals,
        CancellationToken cancellationToken)
    {
        var profile = profileProvider.Get(ApiSpecsIndexProfile);
        var texts = prepared.Texts;

        for (var i = 0; i < evt.Operations.Count; i++)
        {
            var operation = evt.Operations[i];
            var vector = prepared.Vectors[i];

            var apiLocator = new StoredApiLocator(
                evt.ApiContractId,
                evt.RelativePath,
                evt.CommitSha,
                operation.Identifier,
                operation.OperationKind,
                operation.MethodOrDirection,
                operation.PathOrTopic);

            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO retrieval.chunks
                    (id, document_id, source_context, source_entity_id, api_locator, ordinal, content, locator, embedding, embedding_model, fts_config, allowed_principals, document_type, is_current_revision, index_profile, token_count)
                VALUES
                    (@id, NULL, @source_context, @source_entity_id, @api_locator, @ordinal, @content, @locator, @embedding, @embedding_model, CAST(@fts_config AS regconfig), @allowed_principals, @document_type, true, @index_profile, @token_count);
                """,
                conn,
                tx);

            cmd.Parameters.AddWithValue("id", Guid.NewGuid());
            cmd.Parameters.AddWithValue("source_context", ApiContractSourceContext);
            cmd.Parameters.AddWithValue("source_entity_id", evt.ApiContractId);
            cmd.Parameters.Add(new NpgsqlParameter("api_locator", NpgsqlDbType.Jsonb)
            {
                Value = JsonSerializer.Serialize(apiLocator, JsonOptions)
            });
            cmd.Parameters.AddWithValue("ordinal", i);
            cmd.Parameters.AddWithValue("content", texts[i]);
            cmd.Parameters.Add(new NpgsqlParameter("locator", NpgsqlDbType.Jsonb)
            {
                Value = JsonSerializer.Serialize(new ChunkLocator(SectionPath: operation.Identifier), JsonOptions)
            });
            cmd.Parameters.AddWithValue("embedding", new Vector(vector));
            cmd.Parameters.AddWithValue("embedding_model", profile.EmbeddingModel);
            cmd.Parameters.AddWithValue("fts_config", profile.FullTextConfig);
            cmd.Parameters.Add(new NpgsqlParameter("allowed_principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
            {
                Value = principals
            });
            cmd.Parameters.AddWithValue("document_type", evt.ContractKind);
            cmd.Parameters.AddWithValue("index_profile", ApiSpecsIndexProfile);
            cmd.Parameters.AddWithValue("token_count", tokenCounter.CountTokens(texts[i]));

            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static string BuildChunkText(ApiContractIndexedV1 evt, ApiOperationPayloadV1 operation)
    {
        var text = new StringBuilder();
        text.AppendJoin(' ', new[] { operation.OperationKind, operation.MethodOrDirection, operation.PathOrTopic }
            .Where(part => !string.IsNullOrWhiteSpace(part)));
        text.Append('\n').Append("Operation: ").Append(operation.Identifier);
        var simpleNames = QualifiedNamePattern()
            .Matches(string.Join(' ', operation.Identifier, operation.PathOrTopic, operation.Summary))
            .Select(match => match.Value[(match.Value.LastIndexOf('.') + 1)..])
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (simpleNames.Length > 0)
            text.Append('\n').Append("Names: ").AppendJoin(' ', simpleNames);
        text.Append('\n').Append("Contract: ").Append(evt.SourceName).Append('/').Append(evt.RelativePath)
            .Append(" (").Append(evt.ContractKind).Append(' ').Append(evt.SpecVersion).Append(')');
        if (!string.IsNullOrWhiteSpace(evt.Title))
            text.Append(' ').Append(evt.Title);
        if (!string.IsNullOrWhiteSpace(operation.Summary))
            text.Append('\n').Append("Summary: ").Append(operation.Summary);
        text.Append('\n').Append("Auth: ").Append(operation.EffectiveAuthJson);
        if (!string.IsNullOrWhiteSpace(operation.RequestSchemaJson))
            text.Append('\n').Append("Request: ").Append(operation.RequestSchemaJson);
        if (!string.IsNullOrWhiteSpace(operation.ResponseSchemaJson))
            text.Append('\n').Append("Response: ").Append(operation.ResponseSchemaJson);

        return text.ToString();
    }

    // Qualified proto/package names (e.g. shop.billing.ChargeRequest) are single lexemes for the simple FTS parser.
    [GeneratedRegex(@"[A-Za-z_]\w*(?:\.[A-Za-z_]\w*)+")]
    private static partial Regex QualifiedNamePattern();

    private static async Task<Guid[]> ApplyContractAclAsync(
        DbConnection conn,
        DbTransaction tx,
        Guid[] apiContractIds,
        long aclVersion,
        IReadOnlyList<string> allowedPrincipals,
        bool undelete,
        CancellationToken cancellationToken)
    {
        if (apiContractIds.Length == 0)
            return [];

        // ACL-only changes keep a tombstone in place (version still moves forward); index events may lift it.
        const string upsertSql = """
            INSERT INTO retrieval.api_contract_acls (api_contract_id, acl_version, allowed_principals, updated_at)
            SELECT id, @AclVersion, @AllowedPrincipals, now()
            FROM unnest(@ApiContractIds) AS id
            ON CONFLICT (api_contract_id) DO UPDATE
            SET acl_version = EXCLUDED.acl_version,
                allowed_principals = EXCLUDED.allowed_principals,
                is_deleted = retrieval.api_contract_acls.is_deleted AND NOT @Undelete,
                updated_at = now()
            WHERE retrieval.api_contract_acls.acl_version < EXCLUDED.acl_version
            RETURNING api_contract_id;
            """;

        var applied = await conn.QueryAsync<Guid>(new CommandDefinition(
            upsertSql,
            new
            {
                ApiContractIds = apiContractIds,
                AclVersion = aclVersion,
                AllowedPrincipals = allowedPrincipals.ToArray(),
                Undelete = undelete
            },
            transaction: tx,
            cancellationToken: cancellationToken));

        return applied.ToArray();
    }

    private static Task DeleteChunksAsync(
        DbConnection conn,
        DbTransaction tx,
        Guid[] apiContractIds,
        CancellationToken cancellationToken) =>
        conn.ExecuteAsync(new CommandDefinition(
            """
            DELETE FROM retrieval.chunks
            WHERE source_context = @SourceContext
              AND source_entity_id = ANY(@SourceEntityIds);
            """,
            new { SourceContext = ApiContractSourceContext, SourceEntityIds = apiContractIds },
            transaction: tx,
            cancellationToken: cancellationToken));

    // Transaction-scoped per-contract locks (taken in id order to avoid deadlocks) serialize every chunk/guard mutation.
    private static async Task LockContractsAsync(
        DbConnection conn,
        DbTransaction tx,
        Guid[] apiContractIds,
        CancellationToken cancellationToken)
    {
        foreach (var id in apiContractIds.Order())
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_xact_lock(hashtextextended(@LockKey, 0));",
                new { LockKey = $"retrieval.api_contract:{id:D}" },
                transaction: tx,
                cancellationToken: cancellationToken));
        }
    }

    // Keeps the longest prefix whose canonical token count fits the profile cap (binary search on prefix length).
    private string TrimToTokenBudget(string text, int maxTokens)
    {
        if (tokenCounter.CountTokens(text) <= maxTokens)
            return text;

        var low = 0;
        var high = text.Length;
        while (low < high)
        {
            var mid = low + ((high - low + 1) / 2);
            if (tokenCounter.CountTokens(text[..mid]) <= maxTokens)
                low = mid;
            else
                high = mid - 1;
        }

        if (low > 0 && char.IsHighSurrogate(text[low - 1]))
            low--;

        return text[..low];
    }

    private async Task<PreparedApiContractChunks?> PrepareChunksAsync(
        ApiContractIndexedV1 evt,
        CancellationToken cancellationToken)
    {
        if (evt.Operations is not { Count: > 0 })
            return null;

        var profile = profileProvider.Get(ApiSpecsIndexProfile);
        var texts = evt.Operations.Select(o => TrimToTokenBudget(BuildChunkText(evt, o), profile.MaxTokens)).ToArray();
        var embedResult = await embeddingService.EmbedAsync(texts, ApiSpecsIndexProfile, cancellationToken);

        foreach (var vector in embedResult.Vectors)
        {
            if (vector.Length != profile.EmbeddingDimensions)
            {
                throw new EmbeddingDimensionMismatchException(
                    profile.Name,
                    profile.EmbeddingDimensions,
                    vector.Length);
            }
        }

        return new PreparedApiContractChunks(texts, embedResult.Vectors);
    }
}
