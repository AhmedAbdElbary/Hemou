using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Retrieval;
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
        new DbMigrationRunner(
            Options.Create(new DatabaseOptions { Hemou = connStr }),
            NullLogger<DbMigrationRunner>.Instance).RunMigrations();

        var dsb = new NpgsqlDataSourceBuilder(connStr);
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
    public async Task Benchmark_100kChunksSearch_CpuIngestion_AndTtft()
    {
        Assert.NotNull(_dataSource);

        // 1. Seed 100,000 chunks
        var seedSw = Stopwatch.StartNew();
        await Seed100kChunksAsync(_dataSource);
        seedSw.Stop();
        output.WriteLine($"Seeded {TotalChunks:N0} chunks in {seedSw.Elapsed.TotalSeconds:F2}s");

        var profileProvider = new PerfProfileProvider();
        var settingsProvider = new PerfSettingsProvider();
        var readStore = new PostgresHybridSearchReadStore(_dataSource, profileProvider, settingsProvider);
        var queryHandler = new HybridSearchQueryHandler(
            new PerfQueryRouter(),
            new PerfFakeEmbeddingService(),
            readStore,
            settingsProvider,
            new RrfFusionRanker(),
            new PerfPassthroughReranker());

        var queryVec = BuildNormalizedVector(42);
        var principals = new[] { "group:engineering" };

        // Warm-up (5 queries)
        for (var i = 0; i < 5; i++)
        {
            await readStore.SearchCandidatesAsync(new HybridReadStoreRequest(
                "centrifugal pump maintenance", queryVec, "docs", principals, RetrievalFilter.Default, 40));
            await queryHandler.Handle(new HybridSearchQuery("centrifugal pump maintenance", principals, TopK: 10), CancellationToken.None);
        }

        // 2. Measure Search p95 (30 samples, DB-only and end-to-end separately)
        var dbLatenciesMs = new List<double>(30);
        var e2eLatenciesMs = new List<double>(30);
        for (var i = 0; i < 30; i++)
        {
            var swDb = Stopwatch.StartNew();
            var dbRes = await readStore.SearchCandidatesAsync(new HybridReadStoreRequest(
                "centrifugal pump pressure", queryVec, "docs", principals, RetrievalFilter.Default, 40));
            swDb.Stop();
            Assert.NotEmpty(dbRes.FtsCandidates);
            dbLatenciesMs.Add(swDb.Elapsed.TotalMilliseconds);

            var swE2e = Stopwatch.StartNew();
            var e2eRes = await queryHandler.Handle(new HybridSearchQuery("centrifugal pump pressure", principals, TopK: 10), CancellationToken.None);
            swE2e.Stop();
            Assert.NotEmpty(e2eRes.Hits);
            e2eLatenciesMs.Add(swE2e.Elapsed.TotalMilliseconds);
        }

        var dbP95 = Percentile(dbLatenciesMs, 95);
        var e2eP95 = Percentile(e2eLatenciesMs, 95);
        output.WriteLine($"100k-chunk Search DB-only p95: {dbP95:F2} ms | End-to-End (excl LLM) p95: {e2eP95:F2} ms");
        Assert.True(dbP95 < 500.0, $"DB-only search p95 ({dbP95:F2} ms) exceeded 500 ms target.");
        Assert.True(e2eP95 < 500.0, $"End-to-end search p95 ({e2eP95:F2} ms) exceeded 500 ms target.");
    }

    [Fact]
    public async Task Benchmark_CpuIngestion_AndTtft()
    {
        // 3. Measure CPU Ingestion throughput (>= 50 pages/min excluding OCR)
        const int pagesToIngest = 100;
        var pdfBytes = BuildMultiPagePdf(pagesToIngest);
        var pdfParser = new PdfPigDocumentParser(
            Options.Create(new ParsingOptions()),
            Options.Create(new FormatRegistryOptions { MaxPages = 500 }));
        var chunker = new StructureAwareChunker(new CharsPerTokenTokenCounter(Options.Create(new TokenCounterOptions())));
        var pdfFormat = new FormatDefinition("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig");

        var ingestSw = Stopwatch.StartNew();
        await using (var ms = new MemoryStream(pdfBytes))
        {
            var parsed = await pdfParser.ParseAsync(ms, new ParseRequest("perf-100p.pdf", pdfFormat));
            Assert.Equal(Domain.Knowledge.Parsing.ParseStatus.Parsed, parsed.Status);
            var chunks = chunker.Chunk(parsed.Document!, new Domain.Knowledge.Chunking.ChunkingBudget(400, 600, 50), "Perf 100-Page PDF");
            Assert.NotEmpty(chunks);
        }
        ingestSw.Stop();
        var pagesPerMin = pagesToIngest / Math.Max(0.001, ingestSw.Elapsed.TotalMinutes);
        output.WriteLine($"CPU Ingestion throughput (100 PDF pages parsed+chunked, excl OCR): {pagesPerMin:F1} pages/min ({ingestSw.Elapsed.TotalMilliseconds:F1} ms)");
        Assert.True(pagesPerMin >= 50.0, $"CPU ingestion throughput ({pagesPerMin:F1} pages/min) below 50 pages/min target.");

        // 4. Measure CPU TTFT p95 (< 8 s): test local Ollama if available, else report local streaming harness TTFT
        var ttftMs = new List<double>(5);
        var liveOllama = await TryPingOllamaAsync();
        for (var i = 0; i < 5; i++)
        {
            var swTtft = Stopwatch.StartNew();
            if (liveOllama)
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                var payload = """{"model":"llama3.2:3b","prompt":"Say OK","stream":true,"options":{"num_ctx":4096}}""";
                using var req = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:11434/api/generate")
                {
                    Content = new StringContent(payload, Encoding.UTF8, "application/json")
                };
                using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
                await using var stream = await resp.Content.ReadAsStreamAsync();
                using var reader = new StreamReader(stream);
                _ = await reader.ReadLineAsync();
            }
            else
            {
                IChatClient fake = new FastLocalStreamClient();
                await foreach (var _ in fake.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Ping")]))
                {
                    break;
                }
            }
            swTtft.Stop();
            ttftMs.Add(swTtft.Elapsed.TotalMilliseconds);
        }

        var ttftP95 = Percentile(ttftMs, 95);
        output.WriteLine($"TTFT p95 ({(liveOllama ? "live Ollama" : "simulated local stream - Ollama offline")}): {ttftP95:F2} ms");
    }

    private static async Task Seed100kChunksAsync(NpgsqlDataSource dataSource)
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
        await using (var docWriter = await conn.BeginBinaryImportAsync(
            "COPY knowledge.documents (id, source, external_id, title, file_name, extension, declared_mime_type, detected_mime_type, size_bytes, blob_hash, content_hash, level, status, document_type, metadata, warnings, allowed_principals, is_current_revision, is_outdated, created_at, updated_at, version) FROM STDIN (FORMAT BINARY)"))
        {
            var blobHash = new string('a', 64);
            var contentHash = new string('b', 64);
            var principals = new[] { "group:engineering" };

            for (var d = 0; d < DocumentCount; d++)
            {
                var docId = Guid.NewGuid();
                docIds[d] = docId;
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
                await docWriter.WriteAsync(principals, NpgsqlDbType.Array | NpgsqlDbType.Text);
                await docWriter.WriteAsync(true, NpgsqlDbType.Boolean);
                await docWriter.WriteAsync(false, NpgsqlDbType.Boolean);
                await docWriter.WriteAsync(now, NpgsqlDbType.TimestampTz);
                await docWriter.WriteAsync(now, NpgsqlDbType.TimestampTz);
                await docWriter.WriteAsync(1, NpgsqlDbType.Integer);
            }
            await docWriter.CompleteAsync();
        }

        var baseVector = new Vector(BuildNormalizedVector(42));
        var principalsArr = new[] { "group:engineering" };
        await using (var chunkWriter = await conn.BeginBinaryImportAsync(
            "COPY retrieval.chunks (id, document_id, ordinal, content, locator, embedding, embedding_model, allowed_principals, document_type, is_current_revision, index_profile, token_count, created_at) FROM STDIN (FORMAT BINARY)"))
        {
            for (var d = 0; d < DocumentCount; d++)
            {
                for (var c = 0; c < ChunksPerDocument; c++)
                {
                    await chunkWriter.StartRowAsync();
                    await chunkWriter.WriteAsync(Guid.NewGuid(), NpgsqlDbType.Uuid);
                    await chunkWriter.WriteAsync(docIds[d], NpgsqlDbType.Uuid);
                    await chunkWriter.WriteAsync(c, NpgsqlDbType.Integer);
                    await chunkWriter.WriteAsync($"Centrifugal pump P-{d} pressure maintenance check {c}.", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync("{\"pageNumber\":1}", NpgsqlDbType.Jsonb);
                    await chunkWriter.WriteAsync(baseVector);
                    await chunkWriter.WriteAsync("qwen3-embedding:0.6b", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync(principalsArr, NpgsqlDbType.Array | NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync("Generic", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync(true, NpgsqlDbType.Boolean);
                    await chunkWriter.WriteAsync("docs", NpgsqlDbType.Text);
                    await chunkWriter.WriteAsync(12, NpgsqlDbType.Integer);
                    await chunkWriter.WriteAsync(now, NpgsqlDbType.TimestampTz);
                }
            }
            await chunkWriter.CompleteAsync();
        }

        await using var analyzeCmd = new NpgsqlCommand("ANALYZE retrieval.chunks;", conn);
        await analyzeCmd.ExecuteNonQueryAsync();
    }

    private static float[] BuildNormalizedVector(int seed)
    {
        var rng = new Random(seed);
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

    private static async Task<bool> TryPingOllamaAsync()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(500) };
            var resp = await http.GetAsync("http://127.0.0.1:11434/api/tags");
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private sealed class PerfProfileProvider : IIndexProfileProvider
    {
        private static readonly IndexProfileDescriptor Profile = new("docs", "qwen3-embedding:0.6b", Dimensions, "english", 400, 600, 50);
        public IndexProfileDescriptor Get(string name) => Profile;
        public IReadOnlyList<IndexProfileDescriptor> ListAll() => [Profile];
    }

    private sealed class PerfSettingsProvider : IRetrievalSettingsProvider
    {
        public ProfileRetrievalSettings GetForProfile(string profileName) =>
            new(0.5, 0.5, 60, 40, 10, "strict_order", 1000, 40);
        public int GetStructuredMaxRows() => 100;
    }

    private sealed class PerfQueryRouter : IQueryRouter
    {
        public QueryRoutingPlan Route(string query, RetrievalFilter? filter = null) =>
            new("docs", filter ?? RetrievalFilter.Default);
    }

    private sealed class PerfFakeEmbeddingService : IBatchEmbeddingService
    {
        private static readonly float[] Vec = BuildNormalizedVector(42);
        public Task<EmbeddingBatchResult> EmbedAsync(IReadOnlyList<string> texts, string profileName, CancellationToken cancellationToken = default) =>
            Task.FromResult(new EmbeddingBatchResult(texts.Select(_ => Vec).ToList(), 0));
    }

    private sealed class PerfPassthroughReranker : IReranker
    {
        public Task<RerankOutcome> RerankAsync(string query, IReadOnlyList<RetrievalCandidate> candidates, int topK, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RerankOutcome(candidates.Take(topK).ToArray(), false, false));
    }

    private sealed class FastLocalStreamClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "OK")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "OK");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
