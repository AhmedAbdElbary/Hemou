using System.Diagnostics;
using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit.Abstractions;

namespace Hemou.Infrastructure.Tests;

/// <summary>
/// Opt-in CPU benchmark for M9 multi-profile Auto-fallback search (docs + code + api_specs).
/// Run with: $env:HEMOU_RUN_BENCHMARKS = "1"; dotnet test tests\Hemou.Infrastructure.Tests --filter "FullyQualifiedName~MultiProfileRouterBenchmarkTests" --logger "console;verbosity=detailed"
/// Query embedding is a deterministic in-process fake, so latency covers routing, per-profile ACL-filtered hybrid SQL and rank-only fusion (no model inference).
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class MultiProfileRouterBenchmarkTests(PostgresContainerFixture postgres, ITestOutputHelper output)
{
    private const int DocsDims = 1024;
    private const int CodeDims = 768;
    private const int ChunksPerDocument = 50;
    private const int WarmupIterations = 10;
    private const int SampleIterations = 200;

    private static readonly string[] Vocabulary =
    [
        "refund", "order", "invoice", "payment", "policy", "procedure", "handler", "endpoint", "schema", "customer",
        "approval", "settlement", "ledger", "validation", "shipment", "contract", "revision", "clause", "event", "topic"
    ];

    [Fact]
    [Trait("Category", "Benchmark")]
    public async Task CpuBenchmark_MultiProfileFallbackSearch_ReportsP95AndMemory()
    {
        if (Environment.GetEnvironmentVariable("HEMOU_RUN_BENCHMARKS") != "1")
        {
            output.WriteLine("Skipped: set HEMOU_RUN_BENCHMARKS=1 to run the M9 router benchmark.");
            return;
        }

        var chunksPerProfile = int.TryParse(Environment.GetEnvironmentVariable("HEMOU_BENCH_CHUNKS_PER_PROFILE"), out var n) && n > 0 ? n : 10_000;
        var dbName = $"hemou_m9_bench_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }

        var connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = dbName }.ConnectionString;
        try
        {
            await using var provider = BuildProvider(connectionString);
            provider.GetRequiredService<DbMigrationRunner>().RunMigrations();

            var seedWatch = Stopwatch.StartNew();
            foreach (var (profile, dims, seed) in new[] { ("docs", DocsDims, 11), ("code", CodeDims, 23), ("api_specs", CodeDims, 37) })
                await SeedProfileAsync(provider, profile, dims, seed, chunksPerProfile);
            seedWatch.Stop();

            await using (var conn = new NpgsqlConnection(connectionString))
            {
                await conn.OpenAsync();
                await conn.ExecuteAsync("ANALYZE retrieval.chunks;");
            }

            string[] principals = ["role:bench"];
            const string ambiguousQuery = "Tell me about refund approval";

            for (var i = 0; i < WarmupIterations; i++)
                await SearchAsync(provider, ambiguousQuery, principals);

            var process = Process.GetCurrentProcess();
            var managedBefore = GC.GetTotalMemory(forceFullCollection: true);
            var samples = new double[SampleIterations];
            var hitProfiles = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < SampleIterations; i++)
            {
                var sw = Stopwatch.StartNew();
                var result = await SearchAsync(provider, ambiguousQuery, principals);
                sw.Stop();
                samples[i] = sw.Elapsed.TotalMilliseconds;
                foreach (var hit in result.Hits)
                    hitProfiles.Add(hit.IndexProfile);
            }

            process.Refresh();
            var managedAfter = GC.GetTotalMemory(forceFullCollection: false);
            Array.Sort(samples);

            output.WriteLine($"Chunks per profile: {chunksPerProfile} (total {chunksPerProfile * 3}); seed time {seedWatch.Elapsed.TotalSeconds:F1}s");
            output.WriteLine($"Iterations: warm-up {WarmupIterations}, samples {SampleIterations}, concurrency 1");
            output.WriteLine($"Latency ms: p50={Percentile(samples, 0.50):F1} p95={Percentile(samples, 0.95):F1} p99={Percentile(samples, 0.99):F1} max={samples[^1]:F1}");
            output.WriteLine($"Test host memory: working set {process.WorkingSet64 / (1024 * 1024)} MB, peak {process.PeakWorkingSet64 / (1024 * 1024)} MB, managed delta {(managedAfter - managedBefore) / (1024 * 1024)} MB");
            output.WriteLine($"Profiles in fused hits: {string.Join(",", hitProfiles.Order(StringComparer.Ordinal))}");

            Assert.Equal(["api_specs", "code", "docs"], hitProfiles.Order(StringComparer.Ordinal).ToArray());
            Assert.True(Percentile(samples, 0.95) < 500, $"Multi-profile fallback search p95 {Percentile(samples, 0.95):F1} ms exceeds 500 ms.");
        }
        finally
        {
            await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
                new { dbName });
            await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{dbName}\";");
        }
    }

    private static ServiceProvider BuildProvider(string connectionString)
    {
        var settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:Hemou"] = connectionString,
            ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
            ["Hemou:Ai:Provider"] = "Ollama",
            ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
            ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
            ["Hemou:Ai:EmbeddingModel"] = "bench-docs",
            ["Hemou:Ai:EmbeddingDimensions"] = DocsDims.ToString(),
            ["Hemou:Ai:Temperature"] = "0.2",
            ["Hemou:Ingestion:EmbeddingBatchSize"] = "16"
        };
        foreach (var (profile, dims, fts) in new[] { ("docs", DocsDims, "english"), ("code", CodeDims, "simple"), ("api_specs", CodeDims, "simple") })
        {
            settings[$"Hemou:Knowledge:IndexProfiles:{profile}:EmbeddingModel"] = $"bench-{profile}";
            settings[$"Hemou:Knowledge:IndexProfiles:{profile}:EmbeddingDimensions"] = dims.ToString();
            settings[$"Hemou:Knowledge:IndexProfiles:{profile}:FullTextConfig"] = fts;
            settings[$"Hemou:Knowledge:IndexProfiles:{profile}:Chunking:TargetTokens"] = "300";
            settings[$"Hemou:Knowledge:IndexProfiles:{profile}:Chunking:MaxTokens"] = "512";
            settings[$"Hemou:Knowledge:IndexProfiles:{profile}:Chunking:OverlapTokens"] = "0";
        }

        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouRetrieval(config);
        services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator<string, Embedding<float>>>(new DeterministicEmbeddingGenerator()));
        return services.BuildServiceProvider();
    }

    private static async Task SeedProfileAsync(ServiceProvider provider, string profile, int dims, int seed, int chunkCount)
    {
        var random = new Random(seed);
        var documentCount = (chunkCount + ChunksPerDocument - 1) / ChunksPerDocument;
        for (var d = 0; d < documentCount; d++)
        {
            var documentId = Guid.NewGuid();
            // Every tenth document is restricted to another principal so the ACL pre-filter has work to do.
            string[] principals = d % 10 == 0 ? ["role:restricted"] : ["role:bench"];
            var chunks = new List<ChunkProjectionInput>(ChunksPerDocument);
            for (var c = 0; c < ChunksPerDocument && d * ChunksPerDocument + c < chunkCount; c++)
            {
                var words = Enumerable.Range(0, 40).Select(_ => Vocabulary[random.Next(Vocabulary.Length)]);
                chunks.Add(new ChunkProjectionInput(c, $"{profile} chunk {d}-{c}: {string.Join(' ', words)}", RandomUnitVector(random, dims), 60, new ChunkLocatorDto(PageNumber: 1)));
            }

            await using var scope = provider.CreateAsyncScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();
            await uow.BeginAsync();
            await writer.UpsertDocumentMetadataAsync(
                new DocumentMetadataProjectionInput(documentId, $"{profile} document {d}", "Generic", "bench", null, true, principals, new Dictionary<string, string>()));
            await writer.ReplaceDocumentChunksAsync(documentId, chunks, principals, profile);
            await uow.CommitAsync();
        }
    }

    private static async Task<HybridSearchResult> SearchAsync(ServiceProvider provider, string query, IReadOnlyCollection<string> principals)
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(new HybridSearchQuery(query, principals));
    }

    private static double Percentile(double[] sorted, double percentile)
    {
        var index = (int)Math.Ceiling(percentile * sorted.Length) - 1;
        return sorted[Math.Clamp(index, 0, sorted.Length - 1)];
    }

    private static float[] RandomUnitVector(Random random, int dims)
    {
        var vector = new float[dims];
        double norm = 0;
        for (var i = 0; i < dims; i++)
        {
            vector[i] = (float)(random.NextDouble() * 2 - 1);
            norm += vector[i] * vector[i];
        }

        var scale = (float)(1 / Math.Sqrt(norm));
        for (var i = 0; i < dims; i++)
            vector[i] *= scale;
        return vector;
    }

    private sealed class DeterministicEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var dims = options?.ModelId == "bench-docs" ? DocsDims : CodeDims;
            var embeddings = values
                .Select(v => new Embedding<float>(RandomUnitVector(new Random(v.Length), dims)))
                .ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
