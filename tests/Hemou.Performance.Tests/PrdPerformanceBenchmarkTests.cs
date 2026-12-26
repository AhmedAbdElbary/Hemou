using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Deployment;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using OllamaSharp;
using Pgvector;
using Testcontainers.PostgreSql;
using UglyToad.PdfPig.Writer;
using Xunit.Abstractions;

namespace Hemou.Performance.Tests;

[Trait("Category", "Performance")]
public sealed class PrdPerformanceBenchmarkTests(ITestOutputHelper output) : IAsyncLifetime
{
    private const int DocumentCount = 1_000;
    private const int ChunksPerDocument = 100;
    private const int TotalChunks = DocumentCount * ChunksPerDocument; // 100,000 chunks
    private const int Dimensions = 1024;

    private static readonly string[] Vocabulary =
    [
        "centrifugal", "pump", "impeller", "cavitation", "bearing", "vibration", "pressure", "relief", "valve", "actuator",
        "compressor", "turbine", "heat", "exchanger", "boiler", "condenser", "piping", "flange", "gasket", "weld",
        "inspection", "ultrasonic", "radiography", "corrosion", "cathodic", "transformer", "switchgear", "breaker", "relay", "busbar",
        "instrumentation", "transmitter", "thermocouple", "flowmeter", "calibration", "interlock", "shutdown", "alarm", "plc", "scada",
        "material", "certificate", "stainless", "duplex", "carbon", "steel", "tensile", "hardness", "hydrotest", "commissioning"
    ];

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17")
        .WithDatabase("hemou_perf")
        .WithUsername("hemou")
        .WithPassword("hemou_perf_pw")
        .Build();

    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        await _postgres.StartAsync();
        var connStr = _postgres.GetConnectionString();
        var dbOptions = Options.Create(new DatabaseOptions { Hemou = connStr });
        var safetyOptions = Options.Create(new DatabaseSafetyOptions());
        var deploymentOptions = Options.Create(new DeploymentOptions());
        new DbMigrationRunner(
            dbOptions,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOptions, safetyOptions, deploymentOptions),
            new PreMigrationBackupGate(safetyOptions, TimeProvider.System)).RunMigrations();

        var dsb = new NpgsqlDataSourceBuilder(connStr);
        dsb.ConnectionStringBuilder.CommandTimeout = 0;
        dsb.UseVector();
        _dataSource = dsb.Build();
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Benchmark_100kChunksSearch_WithExplainAndConcurrency()
    {
        Assert.NotNull(_dataSource);

        var seedSw = Stopwatch.StartNew();
        await Seed100kDistinctChunksAsync(_dataSource);
        seedSw.Stop();
        output.WriteLine($"Seeded {TotalChunks:N0} distinct chunks in {seedSw.Elapsed.TotalSeconds:F2}s");

        await RunExplainPlansAsync(_dataSource);

        var profileProvider = new PerfProfileProvider();
        var settingsProvider = new PerfSettingsProvider();
        var readStore = new PostgresHybridSearchReadStore(_dataSource, profileProvider, settingsProvider);
        var queryHandler = new HybridSearchQueryHandler(
            new PerfQueryRouter(),
            new PerfDistinctEmbeddingService(),
            readStore,
            settingsProvider,
            new RrfFusionRanker(),
            new PerfPassthroughReranker());

        var queryRng = new Random(99999);
        var callerPrincipals = new[] { "group:p0", "group:p1" };

        // 10 warm-up queries
        for (var i = 0; i < 10; i++)
        {
            var qVec = BuildNormalizedVector(queryRng);
            var qText = $"{Vocabulary[i % Vocabulary.Length]} {Vocabulary[(i + 7) % Vocabulary.Length]}";
            await readStore.SearchCandidatesAsync(new HybridReadStoreRequest(
                qText, qVec, "docs", callerPrincipals, RetrievalFilter.Default, 40));
            await queryHandler.Handle(new HybridSearchQuery(qText, callerPrincipals, TopK: 10), CancellationToken.None);
        }

        // Concurrency = 1 (100 samples)
        await MeasureSearchAsync("Concurrency=1", 1, 100, readStore, queryHandler, queryRng, callerPrincipals);

        // Concurrency = 4 (100 samples)
        await MeasureSearchAsync("Concurrency=4", 4, 100, readStore, queryHandler, queryRng, callerPrincipals);
    }

    [Fact]
    public async Task Benchmark_Ingestion_InProcessAndFullPipeline()
    {
        Assert.NotNull(_dataSource);

        // A. In-process PDF parse + chunk (100 pages)
        const int pdfPages = 100;
        var pdfBytes = BuildMultiPagePdf(pdfPages);
        var pdfParser = new PdfPigDocumentParser(
            Options.Create(new ParsingOptions()),
            Options.Create(new FormatRegistryOptions { MaxPages = 500 }));
        var chunker = new StructureAwareChunker(new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions())));
        var pdfFormat = new FormatDefinition("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig");

        var swInProc = Stopwatch.StartNew();
        await using (var ms = new MemoryStream(pdfBytes))
        {
            var parsed = await pdfParser.ParseAsync(ms, new ParseRequest("perf-100p.pdf", pdfFormat));
            Assert.Equal(Domain.Knowledge.Parsing.ParseStatus.Parsed, parsed.Status);
            var chunks = chunker.Chunk(parsed.Document!, new Domain.Knowledge.Chunking.ChunkingBudget(400, 600, 50), "Perf 100-Page PDF");
            Assert.NotEmpty(chunks);
        }
        swInProc.Stop();
        var inProcPpm = pdfPages / Math.Max(0.0001, swInProc.Elapsed.TotalMinutes);
        output.WriteLine($"Ingestion A (in-process PDF parse+chunk, 100 pages): {inProcPpm:F1} pages/min ({swInProc.Elapsed.TotalMilliseconds:F1} ms)");

        // B. Real pipeline: ParseWorker OS process + chunking + real Ollama qwen3-embedding:0.6b + Postgres index write
        var workerClient = new IsolatedParseWorkerClient(
            Options.Create(new ParsingOptions()),
            Options.Create(new ArchiveOptions()),
            Options.Create(new FormatRegistryOptions { MaxPages = 500, DefaultMaxBytes = 50_000_000, ParseTimeoutSeconds = 30, SniffHeadBytes = 512 }),
            NullLogger<IsolatedParseWorkerClient>.Instance);
        var workerParser = new WorkerBackedDocumentParser(workerClient);
        var htmlFormat = new FormatDefinition("html", [".html"], ["text/html"], true, null, "Html");
        var htmlBody = new StringBuilder("<html><body><h1>Pump Inspection</h1>");
        for (var p = 1; p <= 10; p++)
            htmlBody.Append($"<p>Page {p}: Centrifugal pump P-{p} bearing temperature 65C, discharge pressure 12 bar, vibration 1.2 mm/s.</p>");
        htmlBody.Append("</body></html>");
        var htmlBytes = Encoding.UTF8.GetBytes(htmlBody.ToString());

        IEmbeddingGenerator<string, Embedding<float>> embedder = new OllamaApiClient(new Uri("http://127.0.0.1:11434"), "qwen3-embedding:0.6b");

        const int fullPipelinePages = 10;
        var swFull = Stopwatch.StartNew();
        await using (var hs = new MemoryStream(htmlBytes))
        {
            var parsed = await workerParser.ParseAsync(hs, new ParseRequest("report.html", htmlFormat));
            Assert.Equal(Domain.Knowledge.Parsing.ParseStatus.Parsed, parsed.Status);
            var chunks = chunker.Chunk(parsed.Document!, new Domain.Knowledge.Chunking.ChunkingBudget(400, 600, 50), "HTML Report");
            var texts = chunks.Select(c => c.Content).ToArray();
            var vectors = await embedder.GenerateAsync(texts);

            await using var conn = await _dataSource.OpenConnectionAsync();
            var docId = Guid.NewGuid();
            for (var idx = 0; idx < chunks.Count; idx++)
            {
                await using var cmd = new NpgsqlCommand("""
                    INSERT INTO retrieval.chunks (id, document_id, ordinal, content, locator, embedding, embedding_model, allowed_principals, document_type, is_current_revision, index_profile, token_count)
                    VALUES (@id, @docId, @ord, @content, '{"pageNumber":1}'::jsonb, @vec, 'qwen3-embedding:0.6b', ARRAY['group:p0'], 'Generic', true, 'docs', @tok);
                    """, conn);
                cmd.Parameters.AddWithValue("id", Guid.NewGuid());
                cmd.Parameters.AddWithValue("docId", docId);
                cmd.Parameters.AddWithValue("ord", idx);
                cmd.Parameters.AddWithValue("content", chunks[idx].Content);
                cmd.Parameters.AddWithValue("vec", new Vector(vectors[idx].Vector.ToArray()));
                cmd.Parameters.AddWithValue("tok", chunks[idx].TokenCount);
                await cmd.ExecuteNonQueryAsync();
            }
        }
        swFull.Stop();
        var fullPpm = fullPipelinePages / Math.Max(0.0001, swFull.Elapsed.TotalMinutes);
        output.WriteLine($"Ingestion B (ParseWorker + chunk + real Ollama qwen3-embedding:0.6b + Postgres write, {fullPipelinePages} pages): {fullPpm:F1} pages/min ({swFull.Elapsed.TotalMilliseconds:F1} ms)");
    }

    [Fact]
    public async Task Benchmark_Ollama_Llama32_3b_Ttft_CpuOnly_NumCtx4096()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };

        var ctxBuilder = new StringBuilder();
        ctxBuilder.AppendLine("You are Hemou, an engineering assistant. Answer concisely using only the provided context.");
        ctxBuilder.AppendLine("Context:");
        for (var i = 1; i <= 30; i++)
        {
            ctxBuilder.AppendLine($"[Doc {i}] Centrifugal pump P-{100 + i} operates at 1450 RPM with rated head 45 m, flow 120 m3/h, mechanical seal API Plan 11, bearing housing temperature limit 82 C, vibration alarm 4.5 mm/s RMS.");
        }
        ctxBuilder.AppendLine("Question: What is the bearing housing temperature limit and vibration alarm for pump P-105?");
        var prompt = ctxBuilder.ToString();

        var coldSw = Stopwatch.StartNew();
        await StreamOneOllamaTtftAsync(http, prompt);
        coldSw.Stop();
        output.WriteLine($"Ollama llama3.2:3b cold-load + first-token warm-up: {coldSw.Elapsed.TotalSeconds:F2}s");

        var ttftMs = new List<double>(20);
        for (var i = 0; i < 20; i++)
        {
            var elapsedMs = await StreamOneOllamaTtftAsync(http, prompt);
            ttftMs.Add(elapsedMs);
        }

        var p50 = Percentile(ttftMs, 50);
        var p95 = Percentile(ttftMs, 95);
        output.WriteLine($"Ollama llama3.2:3b CPU TTFT (20 samples, ~1.5-2k token RAG prompt, num_ctx=4096): p50={p50:F1} ms ({p50 / 1000:F2}s), p95={p95:F1} ms ({p95 / 1000:F2}s)");
    }

    private async Task MeasureSearchAsync(
        string label,
        int concurrency,
        int sampleCount,
        PostgresHybridSearchReadStore readStore,
        HybridSearchQueryHandler queryHandler,
        Random rng,
        string[] callerPrincipals)
    {
        var queries = Enumerable.Range(0, sampleCount)
            .Select(i => (
                Text: $"{Vocabulary[i % Vocabulary.Length]} {Vocabulary[(i * 3 + 5) % Vocabulary.Length]}",
                Vec: BuildNormalizedVector(rng)))
            .ToArray();

        var dbBag = new System.Collections.Concurrent.ConcurrentBag<double>();
        await Parallel.ForEachAsync(queries, new ParallelOptions { MaxDegreeOfParallelism = concurrency }, async (q, ct) =>
        {
            var sw = Stopwatch.StartNew();
            _ = await readStore.SearchCandidatesAsync(new HybridReadStoreRequest(
                q.Text, q.Vec, "docs", callerPrincipals, RetrievalFilter.Default, 40), ct);
            sw.Stop();
            dbBag.Add(sw.Elapsed.TotalMilliseconds);
        });
        var dbLatencies = dbBag.ToList();

        var e2eBag = new System.Collections.Concurrent.ConcurrentBag<double>();
        await Parallel.ForEachAsync(queries, new ParallelOptions { MaxDegreeOfParallelism = concurrency }, async (q, ct) =>
        {
            var sw = Stopwatch.StartNew();
            _ = await queryHandler.Handle(new HybridSearchQuery(q.Text, callerPrincipals, TopK: 10), ct);
            sw.Stop();
            e2eBag.Add(sw.Elapsed.TotalMilliseconds);
        });
        var e2eLatencies = e2eBag.ToList();

        output.WriteLine(
            $"{label} DB-only: p50={Percentile(dbLatencies, 50):F2}ms p95={Percentile(dbLatencies, 95):F2}ms p99={Percentile(dbLatencies, 99):F2}ms | " +
            $"E2E (excl LLM): p50={Percentile(e2eLatencies, 50):F2}ms p95={Percentile(e2eLatencies, 95):F2}ms p99={Percentile(e2eLatencies, 99):F2}ms");
    }

    private async Task RunExplainPlansAsync(NpgsqlDataSource dataSource)
    {
        await using var conn = await dataSource.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();

        await using (var setCmd = new NpgsqlCommand("SET LOCAL hnsw.iterative_scan = strict_order; SET LOCAL hnsw.ef_search = 40; SET LOCAL hnsw.max_scan_tuples = 1000;", conn, tx))
            await setCmd.ExecuteNonQueryAsync();

        var qVec = new Vector(BuildNormalizedVector(new Random(77777)));
        var principals = new[] { "group:p0", "group:p1" };

        await using (var vecCmd = new NpgsqlCommand("""
            EXPLAIN (ANALYZE, BUFFERS)
            SELECT c.id AS chunk_id, (1.0 - (c.embedding::vector(1024) <=> @query_vec)) AS score
            FROM retrieval.chunks c
            LEFT JOIN retrieval.document_metadata m ON m.document_id = c.document_id
            WHERE c.index_profile = @index_profile
              AND vector_dims(c.embedding) = 1024
              AND c.allowed_principals && @principals
              AND c.is_current_revision = true
            ORDER BY c.embedding::vector(1024) <=> @query_vec
            LIMIT 40;
            """, conn, tx))
        {
            vecCmd.Parameters.AddWithValue("query_vec", qVec);
            vecCmd.Parameters.AddWithValue("index_profile", "docs");
            vecCmd.Parameters.AddWithValue("principals", principals);
            output.WriteLine("=== EXPLAIN VECTOR LEG (parameterized @index_profile) ===");
            await using var r = await vecCmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                output.WriteLine(r.GetString(0));
        }

        await using (var ftsCmd = new NpgsqlCommand("""
            EXPLAIN (ANALYZE, BUFFERS)
            SELECT c.id AS chunk_id, ts_rank_cd(c.tsv, websearch_to_tsquery('english'::regconfig, @q)) AS score
            FROM retrieval.chunks c
            LEFT JOIN retrieval.document_metadata m ON m.document_id = c.document_id
            WHERE c.index_profile = @index_profile
              AND c.allowed_principals && @principals
              AND c.is_current_revision = true
              AND c.tsv @@ websearch_to_tsquery('english'::regconfig, @q)
            ORDER BY score DESC
            LIMIT 40;
            """, conn, tx))
        {
            ftsCmd.Parameters.AddWithValue("q", "centrifugal cavitation");
            ftsCmd.Parameters.AddWithValue("index_profile", "docs");
            ftsCmd.Parameters.AddWithValue("principals", principals);
            output.WriteLine("=== EXPLAIN FTS LEG ===");
            await using var r = await ftsCmd.ExecuteReaderAsync();
            while (await r.ReadAsync())
                output.WriteLine(r.GetString(0));
        }

        await tx.CommitAsync();
    }

    private static async Task<double> StreamOneOllamaTtftAsync(HttpClient http, string prompt)
    {
        var payload = JsonSerializer.Serialize(new
        {
            model = "llama3.2:3b",
            prompt,
            stream = true,
            options = new { num_ctx = 4096, num_gpu = 0 }
        });

        var sw = Stopwatch.StartNew();
        using var req = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:11434/api/generate")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();

        await using var stream = await resp.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);
        string? line;
        while ((line = await reader.ReadLineAsync()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            using var doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("response", out var tok) && !string.IsNullOrEmpty(tok.GetString()))
            {
                sw.Stop();
                return sw.Elapsed.TotalMilliseconds;
            }
        }
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds;
    }

    private static async Task Seed100kDistinctChunksAsync(NpgsqlDataSource dataSource)
    {
        await using var conn = await dataSource.OpenConnectionAsync();
        var now = DateTimeOffset.UtcNow;

        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO knowledge.blobs (hash, size_bytes, mime_type, reference_count, created_at, updated_at)
            VALUES (@hash, 1024, 'text/plain', 1000, @now, @now)
            ON CONFLICT (hash) DO NOTHING;
            """, conn))
        {
            cmd.Parameters.AddWithValue("hash", new string('a', 64));
            cmd.Parameters.AddWithValue("now", now);
            await cmd.ExecuteNonQueryAsync();
        }

        var docIds = new Guid[DocumentCount];
        var rng = new Random(12345);
        var allPrincipals = Enumerable.Range(0, 15).Select(i => $"group:p{i}").ToArray();

        await using (var docWriter = await conn.BeginBinaryImportAsync(
            "COPY knowledge.documents (id, source, external_id, title, file_name, extension, declared_mime_type, detected_mime_type, size_bytes, blob_hash, content_hash, level, status, document_type, metadata, warnings, allowed_principals, is_current_revision, is_outdated, created_at, updated_at, version) FROM STDIN (FORMAT BINARY)"))
        {
            var blobHash = new string('a', 64);
            var contentHash = new string('b', 64);

            for (var d = 0; d < DocumentCount; d++)
            {
                var docId = Guid.NewGuid();
                docIds[d] = docId;
                var docPrincipals = allPrincipals.Where(_ => rng.NextDouble() < 0.35).ToArray();
                if (docPrincipals.Length == 0)
                    docPrincipals = [allPrincipals[d % allPrincipals.Length]];

                await docWriter.StartRowAsync();
                await docWriter.WriteAsync(docId, NpgsqlDbType.Uuid);
                await docWriter.WriteAsync("perf-corpus", NpgsqlDbType.Text);
                await docWriter.WriteAsync($"perf-doc-{d}.txt", NpgsqlDbType.Text);
                await docWriter.WriteAsync($"Perf Doc {d}", NpgsqlDbType.Text);
                await docWriter.WriteAsync($"perf-doc-{d}.txt", NpgsqlDbType.Text);
                await docWriter.WriteAsync(".txt", NpgsqlDbType.Text);
                await docWriter.WriteAsync("text/plain", NpgsqlDbType.Text);
                await docWriter.WriteAsync("text/plain", NpgsqlDbType.Text);
                await docWriter.WriteAsync(1024L, NpgsqlDbType.Bigint);
                await docWriter.WriteAsync(blobHash, NpgsqlDbType.Char);
                await docWriter.WriteAsync(contentHash, NpgsqlDbType.Char);
                await docWriter.WriteAsync("L2Indexed", NpgsqlDbType.Text);
                await docWriter.WriteAsync("Indexed", NpgsqlDbType.Text);
                await docWriter.WriteAsync("Generic", NpgsqlDbType.Text);
                await docWriter.WriteAsync("{}", NpgsqlDbType.Jsonb);
                await docWriter.WriteAsync("[]", NpgsqlDbType.Jsonb);
                await docWriter.WriteAsync(docPrincipals, NpgsqlDbType.Array | NpgsqlDbType.Text);
                await docWriter.WriteAsync(true, NpgsqlDbType.Boolean);
                await docWriter.WriteAsync(false, NpgsqlDbType.Boolean);
                await docWriter.WriteAsync(now, NpgsqlDbType.TimestampTz);
                await docWriter.WriteAsync(now, NpgsqlDbType.TimestampTz);
                await docWriter.WriteAsync(1, NpgsqlDbType.Integer);
            }
            await docWriter.CompleteAsync();
        }

        await using (var dropIdxCmd = new NpgsqlCommand("DROP INDEX IF EXISTS retrieval.ix_retrieval_chunks_docs_hnsw;", conn))
            await dropIdxCmd.ExecuteNonQueryAsync();

        await using (var chunkWriter = await conn.BeginBinaryImportAsync(
            "COPY retrieval.chunks (id, document_id, ordinal, content, locator, embedding, embedding_model, allowed_principals, document_type, is_current_revision, index_profile, token_count, created_at) FROM STDIN (FORMAT BINARY)"))
        {
            for (var d = 0; d < DocumentCount; d++)
            {
                var chunkPrincipals = allPrincipals.Where(_ => rng.NextDouble() < 0.35).ToArray();
                if (chunkPrincipals.Length == 0)
                    chunkPrincipals = [allPrincipals[d % allPrincipals.Length]];

                for (var c = 0; c < ChunksPerDocument; c++)
                {
                    var vec = new Vector(BuildNormalizedVector(rng));
                    var w1 = Vocabulary[rng.Next(Vocabulary.Length)];
                    var w2 = Vocabulary[rng.Next(Vocabulary.Length)];
                    var w3 = Vocabulary[rng.Next(Vocabulary.Length)];
                    var w4 = Vocabulary[rng.Next(Vocabulary.Length)];

                    await chunkWriter.StartRowAsync();
                    await chunkWriter.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid);
                    await chunkWriter.WriteAsync(docIds[d], NpgsqlDbType.Uuid);
                    await chunkWriter.WriteAsync(c, NpgsqlDbType.Integer);
                    await chunkWriter.WriteAsync($"Unit {d}-{c}: {w1} {w2} inspection and {w3} {w4} verification.", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync("{\"pageNumber\":1}", NpgsqlDbType.Jsonb);
                    await chunkWriter.WriteAsync(vec);
                    await chunkWriter.WriteAsync("qwen3-embedding:0.6b", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync(chunkPrincipals, NpgsqlDbType.Array | NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync("Generic", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync(true, NpgsqlDbType.Boolean);
                    await chunkWriter.WriteAsync("docs", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync(12, NpgsqlDbType.Integer);
                    await chunkWriter.WriteAsync(now, NpgsqlDbType.TimestampTz);
                }
            }
            await chunkWriter.CompleteAsync();
        }

        await using (var createIdxCmd = new NpgsqlCommand("""
            SET max_parallel_maintenance_workers = 0;
            SET maintenance_work_mem = '128MB';
            CREATE INDEX ix_retrieval_chunks_docs_hnsw
                ON retrieval.chunks USING hnsw ((embedding::vector(1024)) vector_cosine_ops)
                WHERE index_profile = 'docs' AND vector_dims(embedding) = 1024;
            """, conn))
            await createIdxCmd.ExecuteNonQueryAsync();

        await using var analyzeCmd = new NpgsqlCommand("ANALYZE retrieval.chunks; ANALYZE retrieval.document_metadata;", conn);
        await analyzeCmd.ExecuteNonQueryAsync();
    }

    private static float[] BuildNormalizedVector(Random rng)
    {
        var vec = new float[Dimensions];
        double sumSq = 0;
        for (var i = 0; i < Dimensions; i++)
        {
            vec[i] = (float)(rng.NextDouble() * 2 - 1);
            sumSq += vec[i] * vec[i];
        }
        var norm = (float)Math.Sqrt(sumSq);
        for (var i = 0; i < Dimensions; i++)
            vec[i] /= norm;
        return vec;
    }

    private static double Percentile(List<double> values, int percentile)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        var idx = (int)Math.Ceiling(percentile / 100.0 * sorted.Length) - 1;
        return sorted[Math.Clamp(idx, 0, sorted.Length - 1)];
    }

    private static byte[] BuildMultiPagePdf(int pageCount)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(UglyToad.PdfPig.Fonts.Standard14Fonts.Standard14Font.Helvetica);
        for (var i = 1; i <= pageCount; i++)
        {
            var page = builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            page.AddText($"Page {i}: Centrifugal pump P-{i} inspection and pressure relief valve test.", 12, new UglyToad.PdfPig.Core.PdfPoint(50, 500), font);
        }
        return builder.Build();
    }

    private sealed class PerfProfileProvider : IIndexProfileProvider
    {
        private static readonly IndexProfileDescriptor Profile = new("docs", "qwen3-embedding:0.6b", Dimensions, "english", 400, 600, 50);
        public IndexProfileDescriptor Get(string name) => Profile;
    }

    private sealed class PerfSettingsProvider : IRetrievalSettingsProvider
    {
        public ProfileRetrievalSettings GetForProfile(string profileName) =>
            new(0.5, 0.5, 60, 40, 10, "strict_order", 1000, 40);
        public int GetStructuredMaxRows() => 100;
        public RouterBranchSettings GetRouterBranchSettings() => new(3, 40);
    }

    private sealed class PerfQueryRouter : IQueryRouter
    {
        public Task<QueryRoutingPlan> RouteAsync(
            string query,
            RetrievalFilter? filter,
            IReadOnlyCollection<string>? scopeOverride,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new QueryRoutingPlan(["docs"], filter ?? RetrievalFilter.Default, RoutingReason.Fallback));
    }

    private sealed class PerfDistinctEmbeddingService : IBatchEmbeddingService
    {
        private readonly Random _rng = new(54321);
        public Task<EmbeddingBatchResult> EmbedAsync(IReadOnlyList<string> texts, string profileName, CancellationToken cancellationToken = default)
        {
            lock (_rng)
            {
                var vectors = texts.Select(_ => BuildNormalizedVector(_rng)).ToList();
                return Task.FromResult(new EmbeddingBatchResult(vectors, 0));
            }
        }
    }

    private sealed class PerfPassthroughReranker : IReranker
    {
        public Task<RerankOutcome> RerankAsync(string query, IReadOnlyList<RetrievalCandidate> candidates, int topK, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RerankOutcome(candidates.Take(topK).ToArray(), false, false));
    }
}
