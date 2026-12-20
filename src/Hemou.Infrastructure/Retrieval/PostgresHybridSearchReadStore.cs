using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Npgsql;
using NpgsqlTypes;
using Pgvector;

namespace Hemou.Infrastructure.Retrieval;

public sealed class PostgresHybridSearchReadStore(
    NpgsqlDataSource dataSource,
    IIndexProfileProvider profileProvider,
    IRetrievalSettingsProvider settingsProvider) : IHybridSearchReadStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private static readonly HashSet<string> AllowedIterativeScanModes = new(StringComparer.Ordinal)
    {
        "strict_order",
        "relaxed_order",
        "off"
    };

    public async Task<HybridCandidateBatch> SearchCandidatesAsync(
        HybridReadStoreRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CallerPrincipals.Count == 0 || request.CandidateLimit <= 0)
            return new HybridCandidateBatch([], [], UsedExactFallback: false);

        var settings = settingsProvider.GetForProfile(request.IndexProfile);
        var efSearch = request.HnswEfSearchOverride ?? settings.HnswEfSearch;
        var maxScanTuples = request.HnswMaxScanTuplesOverride ?? settings.HnswMaxScanTuples;
        var scanMode = AllowedIterativeScanModes.Contains(settings.HnswIterativeScanMode)
            ? settings.HnswIterativeScanMode
            : "strict_order";

        await using var conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var tx = await conn.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        IReadOnlyList<RetrievalCandidate> vectorCandidates = [];
        var usedExactFallback = false;

        if (request.QueryEmbedding is { Length: > 0 })
        {
            await ConfigureIterativeScanAsync(conn, tx, scanMode, efSearch, maxScanTuples, cancellationToken);

            vectorCandidates = await QueryVectorAsync(
                conn,
                tx,
                request,
                cancellationToken);

            if (vectorCandidates.Count < request.CandidateLimit)
            {
                await SetExactScanAsync(conn, tx, enabled: true, cancellationToken);
                var exactCandidates = await QueryVectorAsync(
                    conn,
                    tx,
                    request,
                    cancellationToken);
                await SetExactScanAsync(conn, tx, enabled: false, cancellationToken);

                if (exactCandidates.Count > vectorCandidates.Count)
                {
                    vectorCandidates = exactCandidates;
                    usedExactFallback = true;
                }
            }
        }

        var profile = profileProvider.Get(request.IndexProfile);
        var ftsCandidates = string.IsNullOrWhiteSpace(request.QueryText)
            ? []
            : await QueryFtsAsync(conn, tx, request, profile.FullTextConfig, cancellationToken);

        await tx.CommitAsync(cancellationToken);

        return new HybridCandidateBatch(vectorCandidates, ftsCandidates, usedExactFallback);
    }

    private static async Task ConfigureIterativeScanAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string scanMode,
        int efSearch,
        int maxScanTuples,
        CancellationToken cancellationToken)
    {
        var boundedEfSearch = Math.Clamp(efSearch, 1, 1000);
        var boundedMaxTuples = Math.Clamp(maxScanTuples, 1, 1_000_000);

        var sql = string.Create(
            CultureInfo.InvariantCulture,
            $"""
             SET LOCAL hnsw.iterative_scan = {scanMode};
             SET LOCAL hnsw.ef_search = {boundedEfSearch};
             SET LOCAL hnsw.max_scan_tuples = {boundedMaxTuples};
             """);

        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task SetExactScanAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        bool enabled,
        CancellationToken cancellationToken)
    {
        var flag = enabled ? "off" : "on";
        var sql = $"SET LOCAL enable_indexscan = {flag}; SET LOCAL enable_bitmapscan = {flag};";
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<RetrievalCandidate>> QueryVectorAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        HybridReadStoreRequest request,
        CancellationToken cancellationToken)
    {
        var dimensions = request.QueryEmbedding.Length;
        var sql = new StringBuilder();
        sql.Append(CultureInfo.InvariantCulture,
            $"""
             SELECT
                 c.id AS chunk_id,
                 COALESCE(c.document_id, c.source_entity_id) AS document_id,
                 c.ordinal,
                 c.content,
                 c.locator::text AS locator_json,
                 COALESCE(m.title, NULLIF(CONCAT_WS('/', c.code_locator->>'repo', c.code_locator->>'path'), ''), '') AS title,
                 c.document_type,
                 m.revision_label,
                 c.is_current_revision,
                 COALESCE(m.source, '') AS source,
                 (1.0 - (c.embedding::vector({dimensions}) <=> @query_vec)) AS score,
                 c.code_locator::text AS code_locator_json,
                 c.index_profile,
                 c.api_locator::text AS api_locator_json
             FROM retrieval.chunks c
             LEFT JOIN retrieval.document_metadata m ON m.document_id = c.document_id
             WHERE c.index_profile = @index_profile
               AND vector_dims(c.embedding) = {dimensions}
               AND c.allowed_principals && @principals
               AND (m.document_id IS NULL OR m.allowed_principals && @principals)
             """);

        AppendFilters(sql, request.Filter);
        sql.Append(CultureInfo.InvariantCulture,
            $"""

             ORDER BY c.embedding::vector({dimensions}) <=> @query_vec ASC
             LIMIT @candidate_limit;
             """);

        await using var cmd = new NpgsqlCommand(sql.ToString(), conn, tx);
        cmd.Parameters.AddWithValue("index_profile", request.IndexProfile);
        cmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = request.CallerPrincipals.ToArray()
        });
        cmd.Parameters.AddWithValue("query_vec", new Vector(request.QueryEmbedding));
        cmd.Parameters.AddWithValue("candidate_limit", request.CandidateLimit);
        AddFilterParameters(cmd, request.Filter);

        return await ReadCandidatesAsync(cmd, isVector: true, cancellationToken);
    }

    private static async Task<IReadOnlyList<RetrievalCandidate>> QueryFtsAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        HybridReadStoreRequest request,
        string fullTextConfig,
        CancellationToken cancellationToken)
    {
        var sql = new StringBuilder(
            """
            SELECT
                c.id AS chunk_id,
                COALESCE(c.document_id, c.source_entity_id) AS document_id,
                c.ordinal,
                c.content,
                c.locator::text AS locator_json,
                COALESCE(m.title, NULLIF(CONCAT_WS('/', c.code_locator->>'repo', c.code_locator->>'path'), ''), '') AS title,
                c.document_type,
                m.revision_label,
                c.is_current_revision,
                COALESCE(m.source, '') AS source,
                ts_rank_cd(c.tsv, websearch_to_tsquery(@fts_config::regconfig, @query_text))::double precision AS score,
                c.code_locator::text AS code_locator_json,
                c.index_profile,
                c.api_locator::text AS api_locator_json
            FROM retrieval.chunks c
            LEFT JOIN retrieval.document_metadata m ON m.document_id = c.document_id
            WHERE c.index_profile = @index_profile
              AND c.fts_config = @fts_config::regconfig
              AND c.allowed_principals && @principals
              AND (m.document_id IS NULL OR m.allowed_principals && @principals)
              AND c.tsv @@ websearch_to_tsquery(@fts_config::regconfig, @query_text)
            """);

        AppendFilters(sql, request.Filter);
        sql.Append(
            """

            ORDER BY score DESC, c.id ASC
            LIMIT @candidate_limit;
            """);

        await using var cmd = new NpgsqlCommand(sql.ToString(), conn, tx);
        cmd.Parameters.AddWithValue("index_profile", request.IndexProfile);
        cmd.Parameters.AddWithValue("fts_config", fullTextConfig);
        cmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlDbType.Array | NpgsqlDbType.Text)
        {
            Value = request.CallerPrincipals.ToArray()
        });
        cmd.Parameters.AddWithValue("query_text", request.QueryText);
        cmd.Parameters.AddWithValue("candidate_limit", request.CandidateLimit);
        AddFilterParameters(cmd, request.Filter);

        return await ReadCandidatesAsync(cmd, isVector: false, cancellationToken);
    }

    private static void AppendFilters(StringBuilder sql, RetrievalFilter filter)
    {
        if (!filter.IncludeSuperseded)
            sql.Append("\n  AND c.is_current_revision = true");

        if (!string.IsNullOrWhiteSpace(filter.DocumentType))
            sql.Append("\n  AND c.document_type = @document_type");

        if (!string.IsNullOrWhiteSpace(filter.Source))
            sql.Append("\n  AND m.source = @source");

        if (filter.EffectiveMetadataPredicates.Count > 0)
            sql.Append("\n  AND m.metadata @> @metadata_filter");
    }

    private static void AddFilterParameters(NpgsqlCommand cmd, RetrievalFilter filter)
    {
        if (!string.IsNullOrWhiteSpace(filter.DocumentType))
            cmd.Parameters.AddWithValue("document_type", filter.DocumentType.Trim());

        if (!string.IsNullOrWhiteSpace(filter.Source))
            cmd.Parameters.AddWithValue("source", filter.Source.Trim());

        if (filter.EffectiveMetadataPredicates.Count > 0)
        {
            cmd.Parameters.Add(new NpgsqlParameter("metadata_filter", NpgsqlDbType.Jsonb)
            {
                Value = JsonSerializer.Serialize(filter.EffectiveMetadataPredicates, JsonOptions)
            });
        }
    }

    private static async Task<IReadOnlyList<RetrievalCandidate>> ReadCandidatesAsync(
        NpgsqlCommand cmd,
        bool isVector,
        CancellationToken cancellationToken)
    {
        var results = new List<RetrievalCandidate>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            var chunkId = reader.GetGuid(0);
            var documentId = reader.GetGuid(1);
            var ordinal = reader.GetInt32(2);
            var content = reader.GetString(3);
            var locatorJson = reader.GetString(4);
            var title = reader.GetString(5);
            var documentType = reader.GetString(6);
            var revisionLabel = reader.IsDBNull(7) ? null : reader.GetString(7);
            var isCurrentRevision = reader.GetBoolean(8);
            var source = reader.GetString(9);
            var score = reader.IsDBNull(10) ? 0.0 : reader.GetDouble(10);
            var codeLocatorJson = reader.IsDBNull(11) ? null : reader.GetString(11);
            var indexProfile = reader.GetString(12);
            var apiLocatorJson = reader.IsDBNull(13) ? null : reader.GetString(13);

            var locator = JsonSerializer.Deserialize<ChunkLocator>(locatorJson, JsonOptions)
                ?? new ChunkLocator();
            var codeLocator = string.IsNullOrWhiteSpace(codeLocatorJson)
                ? null
                : JsonSerializer.Deserialize<CodeChunkLocator>(codeLocatorJson, JsonOptions);
            var apiLocator = string.IsNullOrWhiteSpace(apiLocatorJson)
                ? null
                : JsonSerializer.Deserialize<ApiChunkLocator>(apiLocatorJson, JsonOptions);

            results.Add(new RetrievalCandidate(
                chunkId,
                documentId,
                ordinal,
                content,
                locator,
                title,
                documentType,
                revisionLabel,
                isCurrentRevision,
                source,
                VectorScore: isVector ? score : null,
                FtsScore: isVector ? null : score,
                CodeLocator: codeLocator,
                IndexProfile: indexProfile,
                ApiLocator: apiLocator));
        }

        return results;
    }
}
