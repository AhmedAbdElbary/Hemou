using System.Text.Json;
using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class HybridSearchIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:VectorWeight"] = "1.0",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:FtsWeight"] = "1.0",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:RrfK"] = "60",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:CandidateLimit"] = "20",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:FinalTopK"] = "10",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:HnswIterativeScanMode"] = "strict_order",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:HnswMaxScanTuples"] = "20000",
                ["Hemou:Retrieval:HnswEfSearch"] = "64",
                ["Hemou:Retrieval:HnswIterativeScanMaxTuples"] = "20000",
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task AcM3_2_LargeSelectiveAclFixture_UsesPartialHnswIndex_EngagesExactFallback_ZeroLeaks()
    {
        const int totalChunks = 100_000;
        const int authorizedCount = 500; // 0.5% (< 1%)
        const int dims = 1024;
        var restrictedDocId = Guid.NewGuid();
        var authorizedDocId = Guid.NewGuid();

        var queryVec = CreateUnitVector(dims, 0, 1.0f);
        var restrictedVec = new Vector(CreateUnitVector(dims, 0, 1.0f)); // cosine distance 0.0 (nearest!)

        var authorizedVectors = new List<float[]>(authorizedCount);
        for (var i = 0; i < authorizedCount; i++)
        {
            // Authorized vectors are slightly further than restricted vectors (dim 1 component > 0)
            var v = new float[dims];
            v[0] = 0.90f - (i * 0.0005f);
            v[1] = 0.43f + (i * 0.0005f);
            NormalizeInPlace(v);
            authorizedVectors.Add(v);
        }

        var dataSource = _provider.GetRequiredService<NpgsqlDataSource>();
        await using (var conn = await dataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync("TRUNCATE TABLE retrieval.chunks, retrieval.document_metadata;");

            await using (var writer = await conn.BeginBinaryImportAsync(
                "COPY retrieval.chunks (id, document_id, ordinal, content, locator, embedding, embedding_model, allowed_principals, document_type, is_current_revision, index_profile, token_count) FROM STDIN (FORMAT BINARY)"))
            {
                var restrictedPrincipals = new[] { "group:restricted" };
                var authorizedPrincipals = new[] { "group:engineering" };
                const string locatorJson = """{"pageNumber":1}""";

                for (var i = 0; i < totalChunks; i++)
                {
                    var isAuthorized = i < authorizedCount;
                    await writer.StartRowAsync();
                    await writer.WriteAsync(Guid.NewGuid(), NpgsqlTypes.NpgsqlDbType.Uuid);
                    await writer.WriteAsync(isAuthorized ? authorizedDocId : restrictedDocId, NpgsqlTypes.NpgsqlDbType.Uuid);
                    await writer.WriteAsync(i, NpgsqlTypes.NpgsqlDbType.Integer);
                    await writer.WriteAsync(isAuthorized ? $"Authorized piping weld spec {i}" : $"Restricted nuclear spec {i}", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(locatorJson, NpgsqlTypes.NpgsqlDbType.Jsonb);
                    await writer.WriteAsync(isAuthorized ? new Vector(authorizedVectors[i]) : restrictedVec, "vector");
                    await writer.WriteAsync("qwen3-embedding:0.6b", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(isAuthorized ? authorizedPrincipals : restrictedPrincipals, NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync("TechnicalSpecification", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(true, NpgsqlTypes.NpgsqlDbType.Boolean);
                    await writer.WriteAsync("docs", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(10, NpgsqlTypes.NpgsqlDbType.Integer);
                }

                await writer.CompleteAsync();
            }

            await conn.ExecuteAsync("ANALYZE retrieval.chunks;");

            // Verify EXPLAIN uses partial HNSW index ix_retrieval_chunks_docs_hnsw
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync(
                "SET LOCAL enable_seqscan = off; SET LOCAL enable_bitmapscan = off; SET LOCAL hnsw.iterative_scan = strict_order; SET LOCAL hnsw.ef_search = 64; SET LOCAL hnsw.max_scan_tuples = 20000;",
                transaction: tx);
            var explainLines = new List<string>();
            await using (var explainCmd = new NpgsqlCommand(
                """
                EXPLAIN (FORMAT TEXT)
                SELECT c.id
                FROM retrieval.chunks c
                WHERE c.index_profile = 'docs'
                  AND vector_dims(c.embedding) = 1024
                  AND c.allowed_principals && @principals
                  AND c.is_current_revision = true
                ORDER BY c.embedding::vector(1024) <=> @qvec ASC
                LIMIT 10;
                """,
                conn,
                tx))
            {
                explainCmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
                {
                    Value = new[] { "group:engineering" }
                });
                explainCmd.Parameters.AddWithValue("qvec", new Vector(queryVec));
                await using var reader = await explainCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    explainLines.Add(reader.GetString(0));
            }
            await tx.CommitAsync();

            var explainText = string.Join("\n", explainLines);
            Assert.Contains("ix_retrieval_chunks_docs_hnsw", explainText, StringComparison.OrdinalIgnoreCase);
        }

        using var scope = _provider.CreateScope();
        var readStore = scope.ServiceProvider.GetRequiredService<IHybridSearchReadStore>();

        // 1. Force scan-budget exhaustion (max_scan_tuples = 200) -> exact ACL-filtered fallback must engage
        var fallbackBatch = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest(
                QueryText: "",
                QueryEmbedding: queryVec,
                IndexProfile: "docs",
                CallerPrincipals: ["group:engineering"],
                Filter: RetrievalFilter.Default,
                CandidateLimit: 10,
                HnswEfSearchOverride: 10,
                HnswMaxScanTuplesOverride: 200));

        Assert.Equal(10, fallbackBatch.VectorCandidates.Count);
        Assert.All(fallbackBatch.VectorCandidates, c => Assert.Equal(authorizedDocId, c.DocumentId));

        // 2. Compare recall@10 against exact kNN
        await using var verifyConn = await dataSource.OpenConnectionAsync();
        await using var exactTx = await verifyConn.BeginTransactionAsync();
        await verifyConn.ExecuteAsync("SET LOCAL enable_indexscan = off; SET LOCAL enable_bitmapscan = off;", transaction: exactTx);
        var exactTop10 = new HashSet<Guid>();
        await using (var exactCmd = new NpgsqlCommand(
            """
            SELECT c.id
            FROM retrieval.chunks c
            WHERE c.index_profile = 'docs'
              AND vector_dims(c.embedding) = 1024
              AND c.allowed_principals && @principals
              AND c.is_current_revision = true
            ORDER BY c.embedding::vector(1024) <=> @qvec ASC
            LIMIT 10;
            """,
            verifyConn,
            exactTx))
        {
            exactCmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
            {
                Value = new[] { "group:engineering" }
            });
            exactCmd.Parameters.AddWithValue("qvec", new Vector(queryVec));
            await using var reader = await exactCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                exactTop10.Add(reader.GetGuid(0));
        }
        await exactTx.CommitAsync();

        var returnedIds = fallbackBatch.VectorCandidates.Select(c => c.ChunkId).ToHashSet();
        var overlap = returnedIds.Intersect(exactTop10).Count();
        Assert.Equal(10, overlap);
    }

    [Fact]
    public async Task AcM3_2_NaturalHnswScan_AndTinyMaxScanTuplesExactFallback_ZeroLeaks()
    {
        // F4: Shape fixture (20k chunks, ~12.5% authorized, nearer restricted vectors) so Postgres picks ix_retrieval_chunks_docs_hnsw NATURALLY without planner flags.
        const int totalChunks = 20_000;
        const int authorizedCount = 2_500;
        const int dims = 1024;
        var restrictedDocId = Guid.NewGuid();
        var authorizedDocId = Guid.NewGuid();

        var queryVec = CreateUnitVector(dims, 0, 1.0f);
        var restrictedVec = new Vector(CreateUnitVector(dims, 0, 1.0f));

        var authorizedVectors = new List<float[]>(authorizedCount);
        for (var i = 0; i < authorizedCount; i++)
        {
            var v = new float[dims];
            v[0] = 0.90f - (i * 0.0001f);
            v[1] = 0.43f + (i * 0.0001f);
            NormalizeInPlace(v);
            authorizedVectors.Add(v);
        }

        var dataSource = _provider.GetRequiredService<NpgsqlDataSource>();
        await using (var conn = await dataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync("TRUNCATE TABLE retrieval.chunks, retrieval.document_metadata;");

            await using (var writer = await conn.BeginBinaryImportAsync(
                "COPY retrieval.chunks (id, document_id, ordinal, content, locator, embedding, embedding_model, allowed_principals, document_type, is_current_revision, index_profile, token_count) FROM STDIN (FORMAT BINARY)"))
            {
                var restrictedPrincipals = new[] { "group:restricted" };
                var authorizedPrincipals = new[] { "group:engineering" };
                const string locatorJson = """{"pageNumber":1}""";

                for (var i = 0; i < totalChunks; i++)
                {
                    var isAuthorized = i < authorizedCount;
                    await writer.StartRowAsync();
                    await writer.WriteAsync(Guid.NewGuid(), NpgsqlTypes.NpgsqlDbType.Uuid);
                    await writer.WriteAsync(isAuthorized ? authorizedDocId : restrictedDocId, NpgsqlTypes.NpgsqlDbType.Uuid);
                    await writer.WriteAsync(i, NpgsqlTypes.NpgsqlDbType.Integer);
                    await writer.WriteAsync(isAuthorized ? $"Authorized spec {i}" : $"Restricted spec {i}", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(locatorJson, NpgsqlTypes.NpgsqlDbType.Jsonb);
                    await writer.WriteAsync(isAuthorized ? new Vector(authorizedVectors[i]) : restrictedVec, "vector");
                    await writer.WriteAsync("qwen3-embedding:0.6b", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(isAuthorized ? authorizedPrincipals : restrictedPrincipals, NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync("TechnicalSpecification", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(true, NpgsqlTypes.NpgsqlDbType.Boolean);
                    await writer.WriteAsync("docs", NpgsqlTypes.NpgsqlDbType.Text);
                    await writer.WriteAsync(10, NpgsqlTypes.NpgsqlDbType.Integer);
                }

                await writer.CompleteAsync();
            }

            await conn.ExecuteAsync("ANALYZE retrieval.chunks;");

            // (a) Verify EXPLAIN naturally picks ix_retrieval_chunks_docs_hnsw with NO planner flags forced
            await using var tx = await conn.BeginTransactionAsync();
            await conn.ExecuteAsync("SET LOCAL hnsw.iterative_scan = strict_order; SET LOCAL hnsw.ef_search = 64; SET LOCAL hnsw.max_scan_tuples = 20000;", transaction: tx);
            var explainLines = new List<string>();
            await using (var explainCmd = new NpgsqlCommand(
                """
                EXPLAIN (FORMAT TEXT)
                SELECT c.id
                FROM retrieval.chunks c
                LEFT JOIN retrieval.document_metadata m ON m.document_id = c.document_id
                WHERE c.index_profile = 'docs'
                  AND vector_dims(c.embedding) = 1024
                  AND c.allowed_principals && @principals
                  AND (m.document_id IS NULL OR m.allowed_principals && @principals)
                  AND c.is_current_revision = true
                ORDER BY c.embedding::vector(1024) <=> @qvec ASC
                LIMIT 10;
                """,
                conn,
                tx))
            {
                explainCmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
                {
                    Value = new[] { "group:engineering" }
                });
                explainCmd.Parameters.AddWithValue("qvec", new Vector(queryVec));
                await using var reader = await explainCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                    explainLines.Add(reader.GetString(0));
            }
            await tx.CommitAsync();

            var explainText = string.Join("\n", explainLines);
            Assert.Contains("ix_retrieval_chunks_docs_hnsw", explainText, StringComparison.OrdinalIgnoreCase);
        }

        using var scope = _provider.CreateScope();
        var readStore = scope.ServiceProvider.GetRequiredService<IHybridSearchReadStore>();

        // (a) Natural HNSW iterative scan path
        var hnswBatch = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest(
                QueryText: "",
                QueryEmbedding: queryVec,
                IndexProfile: "docs",
                CallerPrincipals: ["group:engineering"],
                Filter: RetrievalFilter.Default,
                CandidateLimit: 10,
                HnswEfSearchOverride: 64,
                HnswMaxScanTuplesOverride: 20000));

        Assert.Equal(10, hnswBatch.VectorCandidates.Count);
        Assert.All(hnswBatch.VectorCandidates, c => Assert.Equal(authorizedDocId, c.DocumentId));

        // (b) Tiny HnswMaxScanTuples -> budget exhausted -> UsedExactFallback=true, exact authorized top-K, 0 leaks
        var fallbackBatch = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest(
                QueryText: "",
                QueryEmbedding: queryVec,
                IndexProfile: "docs",
                CallerPrincipals: ["group:engineering"],
                Filter: RetrievalFilter.Default,
                CandidateLimit: 10,
                HnswEfSearchOverride: 10,
                HnswMaxScanTuplesOverride: 15));

        Assert.True(fallbackBatch.UsedExactFallback);
        Assert.Equal(10, fallbackBatch.VectorCandidates.Count);
        Assert.All(fallbackBatch.VectorCandidates, c => Assert.Equal(authorizedDocId, c.DocumentId));

        // Compare recall vs exact kNN
        await using var verifyConn = await dataSource.OpenConnectionAsync();
        await using var exactTx = await verifyConn.BeginTransactionAsync();
        await verifyConn.ExecuteAsync("SET LOCAL enable_indexscan = off; SET LOCAL enable_bitmapscan = off;", transaction: exactTx);
        var exactTop10 = new HashSet<Guid>();
        await using (var exactCmd = new NpgsqlCommand(
            """
            SELECT c.id
            FROM retrieval.chunks c
            WHERE c.index_profile = 'docs'
              AND vector_dims(c.embedding) = 1024
              AND c.allowed_principals && @principals
              AND c.is_current_revision = true
            ORDER BY c.embedding::vector(1024) <=> @qvec ASC
            LIMIT 10;
            """,
            verifyConn,
            exactTx))
        {
            exactCmd.Parameters.Add(new NpgsqlParameter("principals", NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Text)
            {
                Value = new[] { "group:engineering" }
            });
            exactCmd.Parameters.AddWithValue("qvec", new Vector(queryVec));
            await using var reader = await exactCmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                exactTop10.Add(reader.GetGuid(0));
        }
        await exactTx.CommitAsync();

        Assert.Equal(10, fallbackBatch.VectorCandidates.Select(c => c.ChunkId).ToHashSet().Intersect(exactTop10).Count());
        Assert.True(hnswBatch.VectorCandidates.Select(c => c.ChunkId).ToHashSet().Intersect(exactTop10).Count() >= 8);
    }

    [Fact]
    public async Task AcM3_3_Filters_CurrentOnlyDefault_IncludeSuperseded_TypeSourceAndMetadata()
    {
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("TRUNCATE TABLE retrieval.chunks, retrieval.document_metadata;");
        }

        var revADocId = Guid.NewGuid();
        var revBDocId = Guid.NewGuid();
        var specDocId = Guid.NewGuid();
        var vec = CreateUnitVector(1024, 0, 1.0f);

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();

            await writer.ReplaceDocumentChunksAsync(
                revADocId,
                [new ChunkProjectionInput(0, "Weld inspection clause Rev A", vec, 8, new ChunkLocatorDto(PageNumber: 1), "Drawing", false)],
                ["group:engineering"],
                "docs");
            await writer.UpsertDocumentMetadataAsync(new DocumentMetadataProjectionInput(
                revADocId, "docs-drawings", "Drawing 1234-ME-DWG-001 Rev A", "Drawing", "A", false, ["group:engineering"],
                new Dictionary<string, string> { ["drawing_number"] = "1234-ME-DWG-001", ["revision"] = "A" }));

            await writer.ReplaceDocumentChunksAsync(
                revBDocId,
                [new ChunkProjectionInput(0, "Weld inspection clause Rev B updated", vec, 8, new ChunkLocatorDto(PageNumber: 1), "Drawing", true)],
                ["group:engineering"],
                "docs");
            await writer.UpsertDocumentMetadataAsync(new DocumentMetadataProjectionInput(
                revBDocId, "docs-drawings", "Drawing 1234-ME-DWG-001 Rev B", "Drawing", "B", true, ["group:engineering"],
                new Dictionary<string, string> { ["drawing_number"] = "1234-ME-DWG-001", ["revision"] = "B" }));

            await writer.ReplaceDocumentChunksAsync(
                specDocId,
                [new ChunkProjectionInput(0, "Weld inspection radiographic testing 100%", vec, 8, new ChunkLocatorDto(PageNumber: 3), "TechnicalSpecification", true)],
                ["group:engineering"],
                "docs");
            await writer.UpsertDocumentMetadataAsync(new DocumentMetadataProjectionInput(
                specDocId, "docs-specs", "Piping Spec SP-200", "TechnicalSpecification", "C01", true, ["group:engineering"],
                new Dictionary<string, string> { ["spec_number"] = "SP-200", ["revision"] = "C01" }));

            await uow.CommitAsync();
        }

        using var queryScope = _provider.CreateScope();
        var readStore = queryScope.ServiceProvider.GetRequiredService<IHybridSearchReadStore>();

        // 1. Default: current revisions only (excludes Rev A)
        var currentOnly = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest("weld inspection", vec, "docs", ["group:engineering"], RetrievalFilter.Default, 10));
        var currentDocIds = currentOnly.VectorCandidates.Select(c => c.DocumentId).Concat(currentOnly.FtsCandidates.Select(c => c.DocumentId)).ToHashSet();
        Assert.DoesNotContain(revADocId, currentDocIds);
        Assert.Contains(revBDocId, currentDocIds);
        Assert.Contains(specDocId, currentDocIds);

        // 2. IncludeSuperseded = true: includes Rev A
        var withSuperseded = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest("weld inspection", vec, "docs", ["group:engineering"], new RetrievalFilter(IncludeSuperseded: true), 10));
        var supersededDocIds = withSuperseded.VectorCandidates.Select(c => c.DocumentId).ToHashSet();
        Assert.Contains(revADocId, supersededDocIds);
        Assert.Contains(revBDocId, supersededDocIds);

        // 3. DocumentType + Metadata predicate filter
        var drawingFiltered = await readStore.SearchCandidatesAsync(
            new HybridReadStoreRequest(
                "weld inspection",
                vec,
                "docs",
                ["group:engineering"],
                new RetrievalFilter(
                    DocumentType: "Drawing",
                    Source: "docs-drawings",
                    IncludeSuperseded: false,
                    MetadataPredicates: new Dictionary<string, string> { ["drawing_number"] = "1234-ME-DWG-001" }),
                10));
        Assert.Single(drawingFiltered.VectorCandidates);
        Assert.Equal(revBDocId, drawingFiltered.VectorCandidates[0].DocumentId);
        Assert.Equal("B", drawingFiltered.VectorCandidates[0].RevisionLabel);

        // 4. Verify FTS query plan can use ix_retrieval_chunks_tsv_gin (F1)
        var dataSource = _provider.GetRequiredService<NpgsqlDataSource>();
        await using (var explainConn = await dataSource.OpenConnectionAsync())
        await using (var explainTx = await explainConn.BeginTransactionAsync())
        {
            await explainConn.ExecuteAsync("ANALYZE retrieval.chunks;", transaction: explainTx);
            await explainConn.ExecuteAsync("SET LOCAL enable_seqscan = off;", transaction: explainTx);
            await using var cmd = new NpgsqlCommand(
                """
                EXPLAIN (FORMAT TEXT)
                SELECT c.id
                FROM retrieval.chunks c
                WHERE c.index_profile = 'docs'
                  AND c.fts_config = @fts_config::regconfig
                  AND c.tsv @@ websearch_to_tsquery(@fts_config::regconfig, @query_text)
                LIMIT 10;
                """,
                explainConn,
                explainTx);
            cmd.Parameters.AddWithValue("fts_config", "english");
            cmd.Parameters.AddWithValue("query_text", "weld inspection");
            var lines = new List<string>();
            await using (var reader = await cmd.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                    lines.Add(reader.GetString(0));
            }
            await explainTx.CommitAsync();

            var ftsExplain = string.Join("\n", lines);
            Assert.Contains("ix_retrieval_chunks_tsv_gin", ftsExplain, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static float[] CreateUnitVector(int dims, int hotIndex, float value)
    {
        var v = new float[dims];
        v[hotIndex] = value;
        return v;
    }

    private static void NormalizeInPlace(float[] v)
    {
        double sum = 0;
        for (var i = 0; i < v.Length; i++)
            sum += v[i] * (double)v[i];
        var norm = (float)Math.Sqrt(sum);
        if (norm > 0)
        {
            for (var i = 0; i < v.Length; i++)
                v[i] /= norm;
        }
    }
}
