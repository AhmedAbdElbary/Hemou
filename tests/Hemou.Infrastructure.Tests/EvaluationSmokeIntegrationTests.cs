using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Evaluation;
using Hemou.Application.Evaluation.Contracts;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Evaluation;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Evaluation;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Classification;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Revisions;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class EvaluationSmokeIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private string _blobRoot = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m6_eval_{Guid.NewGuid():N}";
        _blobRoot = Path.Combine(Path.GetTempPath(), $"hemou-eval-blobs-{Guid.NewGuid():N}");
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = _dbName
        }.ConnectionString;

        var repoRoot = Directory.GetParent(ResolveDatasetPath())!.Parent!.FullName;
        var config = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(repoRoot, "src", "Hemou.Api", "appsettings.json"), optional: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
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
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:BlobStore:Provider"] = "LocalFileSystem",
                ["Hemou:BlobStore:LocalRootPath"] = _blobRoot,
                ["Hemou:DocumentIntelligence:Classification:EnableLlmFallback"] = "false",
                ["Hemou:DocumentIntelligence:Extraction:EnableLlmFallback"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new StubUnitEmbeddingGenerator());
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        services.AddHemouKnowledgeStorage(config);
        services.AddHemouKnowledgeFormats(config);
        services.AddHemouKnowledgeParsing(config);
        services.AddHemouKnowledgeChunking(config);
        services.AddHemouKnowledgeClassification(config);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeExtraction(config);
        services.AddHemouKnowledgeRevisions(config);
        services.AddHemouKnowledgeIngestion(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouEvaluation(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        if (Directory.Exists(_blobRoot))
            Directory.Delete(_blobRoot, recursive: true);
        await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
        await adminConn.OpenAsync();
        await adminConn.ExecuteAsync(
            $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
            new { dbName = _dbName });
        await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
    }

    [Fact]
    public async Task SmokeEvalRun_Persists52Questions_PassesDeterministicGates_AndMarksLlmMetricsUnmeasured()
    {
        using var scope = _provider.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var runner = scope.ServiceProvider.GetRequiredService<IEvaluationRunner>();
        var repo = scope.ServiceProvider.GetRequiredService<IEvalRunRepository>();
        var readStore = scope.ServiceProvider.GetRequiredService<IEvalReadStore>();

        await uow.BeginAsync();
        var run = await runner.ExecuteAsync(EvalMode.Smoke);
        repo.Add(run);
        await uow.SaveChangesAsync();
        await uow.CommitAsync();

        Assert.Equal(EvalRunStatus.Completed, run.Status);
        var parsedMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(run.MetricsJson)!;
        var failedNames = string.Join(", ", parsedMetrics.Metrics.Where(m => m.Outcome == MetricOutcome.Failed).Select(m => $"{m.Name}={m.Value} (note={m.Note})"));
        Assert.False(run.RegressionDetected, $"Regressed: {failedNames}");
        Assert.True(run.Results.Count >= 50, $"Expected >= 50 questions, got {run.Results.Count}");

        var detail = await readStore.GetRunAsync(run.Id.Value);
        Assert.NotNull(detail);
        Assert.Equal(run.Results.Count, detail.Results.Count);

        var byName = detail.Summary.Metrics.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("Passed", byName["recall_at_10"].Outcome);
        Assert.Equal("Passed", byName["citation_precision"].Outcome);
        Assert.Equal("Passed", byName["abstention_accuracy"].Outcome);
        Assert.Equal("Passed", byName["unauthorized_results"].Outcome);
        Assert.Equal(0.0, byName["unauthorized_results"].Value);

        // Unmeasured LLM/runtime metrics must NEVER be reported as Passed
        foreach (var unmeasuredName in new[] { "faithfulness", "relevance", "cpu_p95_ttft_seconds", "token_cost", "llm_judge_score" })
        {
            Assert.Null(byName[unmeasuredName].Value);
            Assert.Equal("Unmeasured", byName[unmeasuredName].Outcome);
        }
    }

    [Fact]
    public async Task FullEvalRun_FabricatedCitationFreeAnswer_FailsCitationPrecision_AndScoresRubricOrUnmeasured()
    {
        var opts = _provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<EvaluationOptions>>();

        // 1. Fabricated citation-free answer + non-JSON judge -> citation_precision=0 (Failed), judge/faithfulness Unmeasured (never 1.0)
        var uncalibratedRunner = new EvaluationRunner(opts, new FabricatedChatClient(returnValidJudgeJson: false));
        var uncalibratedRun = await uncalibratedRunner.ExecuteAsync(EvalMode.Full);
        var uncalibratedMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(uncalibratedRun.MetricsJson)!;

        Assert.Equal(0.0, uncalibratedMetrics.Find("citation_precision")?.Value);
        Assert.Equal(MetricOutcome.Failed, uncalibratedMetrics.Find("citation_precision")?.Outcome);
        Assert.Equal(MetricOutcome.Unmeasured, uncalibratedMetrics.Find("faithfulness")?.Outcome);
        Assert.Null(uncalibratedMetrics.Find("faithfulness")?.Value);
        Assert.Equal(MetricOutcome.Unmeasured, uncalibratedMetrics.Find("llm_judge_score")?.Outcome);
        Assert.Null(uncalibratedMetrics.Find("llm_judge_score")?.Value);

        // 2. Valid rubric JSON judge -> Diagnostic with parsed score
        var rubricRunner = new EvaluationRunner(opts, new FabricatedChatClient(returnValidJudgeJson: true));
        var rubricRun = await rubricRunner.ExecuteAsync(EvalMode.Full);
        var rubricMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(rubricRun.MetricsJson)!;

        Assert.Equal(MetricOutcome.Diagnostic, rubricMetrics.Find("llm_judge_score")?.Outcome);
        Assert.Equal(0.4, rubricMetrics.Find("llm_judge_score")!.Value!.Value, 6);
        Assert.Equal(MetricOutcome.Diagnostic, rubricMetrics.Find("faithfulness")?.Outcome);
        Assert.Equal(0.4, rubricMetrics.Find("faithfulness")!.Value!.Value, 6);
    }

    [Fact]
    public async Task SmokeEvalRun_DetectsFieldAccuracyFailure_UnauthorizedResult_AndUnexpectedReingestEmbeddingCall()
    {
        var opts = _provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<EvaluationOptions>>();
        var metadataProbe = _provider.GetRequiredService<IEvalMetadataProbe>();

        // 1. Wrong field expectation lowers field_accuracy and fails
        var tempDataset = Path.Combine(Path.GetTempPath(), $"hemou-eval-badfield-{Guid.NewGuid():N}.json");
        try
        {
            var repoDatasetPath = ResolveDatasetPath();
            var json = await File.ReadAllTextAsync(repoDatasetPath);
            json = json.Replace("\"spec_number\": \"SP-200\"", "\"spec_number\": \"WRONG-9999\"");
            await File.WriteAllTextAsync(tempDataset, json);

            var badFieldRunner = new EvaluationRunner(opts, metadataProbe: metadataProbe);
            var badFieldRun = await badFieldRunner.ExecuteAsync(EvalMode.Smoke, tempDataset);
            var badFieldMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(badFieldRun.MetricsJson)!;

            Assert.True(badFieldRun.RegressionDetected);
            Assert.Equal(MetricOutcome.Failed, badFieldMetrics.Find("field_accuracy")?.Outcome);
            Assert.True(badFieldMetrics.Find("field_accuracy")?.Value < 0.95);
        }
        finally
        {
            if (File.Exists(tempDataset))
                File.Delete(tempDataset);
        }

        // 2. Unauthorized chunk returned to Reader increments unauthorized_results and fails
        var leakyRunner = new EvaluationRunner(opts, retrievalProbe: new LeakyRetrievalProbe());
        var leakyRun = await leakyRunner.ExecuteAsync(EvalMode.Smoke);
        var leakyMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(leakyRun.MetricsJson)!;

        Assert.True(leakyRun.RegressionDetected);
        Assert.Equal(MetricOutcome.Failed, leakyMetrics.Find("unauthorized_results")?.Outcome);
        Assert.True(leakyMetrics.Find("unauthorized_results")?.Value > 0);

        // 3. Unexpected embedding call on unchanged re-ingest fails
        var reingestFailRunner = new EvaluationRunner(opts, reingestProbe: new UnexpectedCallReingestProbe());
        var reingestFailRun = await reingestFailRunner.ExecuteAsync(EvalMode.Smoke);
        var reingestMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(reingestFailRun.MetricsJson)!;

        Assert.True(reingestFailRun.RegressionDetected);
        Assert.Equal(MetricOutcome.Failed, reingestMetrics.Find("reingest_unchanged_embedding_calls")?.Outcome);
        Assert.Equal(1.0, reingestMetrics.Find("reingest_unchanged_embedding_calls")?.Value);
    }

    [Fact]
    public async Task FullEvalRun_OutOfRangeCitationMarker_ScoresHalfAndFails_AndNullChatClientMarksCitationPrecisionUnmeasured()
    {
        var opts = _provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<EvaluationOptions>>();

        // 1. Out-of-range [999] alongside valid [1] must score 0.5 (Failed), not 1.0
        var outOfRangeRunner = new EvaluationRunner(opts, new OutOfRangeCitationChatClient());
        var outOfRangeRun = await outOfRangeRunner.ExecuteAsync(EvalMode.Full);
        var outOfRangeMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(outOfRangeRun.MetricsJson)!;

        Assert.Equal(0.5, outOfRangeMetrics.Find("citation_precision")!.Value!.Value, 6);
        Assert.Equal(MetricOutcome.Failed, outOfRangeMetrics.Find("citation_precision")?.Outcome);

        // 1b. Numeric-overflow [2147483648] alongside valid [1] must also score 0.5 (Failed)
        var overflowRunner = new EvaluationRunner(opts, new OverflowCitationChatClient());
        var overflowRun = await overflowRunner.ExecuteAsync(EvalMode.Full);
        var overflowMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(overflowRun.MetricsJson)!;

        Assert.Equal(0.5, overflowMetrics.Find("citation_precision")!.Value!.Value, 6);
        Assert.Equal(MetricOutcome.Failed, overflowMetrics.Find("citation_precision")?.Outcome);

        // 2. Full mode with chatClient == null must mark citation_precision Unmeasured (never 1.0 / Passed)
        var nullClientRunner = new EvaluationRunner(opts, chatClient: null);
        var nullClientRun = await nullClientRunner.ExecuteAsync(EvalMode.Full);
        var nullClientMetrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(nullClientRun.MetricsJson)!;

        Assert.Equal(MetricOutcome.Unmeasured, nullClientMetrics.Find("citation_precision")?.Outcome);
        Assert.Null(nullClientMetrics.Find("citation_precision")?.Value);
    }

    [Fact]
    public async Task ReingestProbe_WithoutIngestionDepsReturnsNull_AndWithBrokenSkipDetectsNonZeroEmbeddingCalls()
    {
        // Unwired probe returns null -> Unmeasured
        var unwired = new Hemou.Infrastructure.Knowledge.Evaluation.KnowledgeEvalReingestProbe();
        Assert.Null(await unwired.MeasureUnchangedReingestEmbeddingCallsAsync());

        // Real IngestDocumentService with a DocumentRepository that marks the loaded document outdated
        // on Pass 2 (simulating broken hash-skip) must invoke IBatchEmbeddingService and return > 0!
        var countingProbe = new Hemou.Infrastructure.Knowledge.Evaluation.KnowledgeEvalReingestProbe(
            _provider.GetRequiredService<IServiceScopeFactory>(),
            inner => new ForceOutdatedDocumentRepository(inner));

        var calls = await countingProbe.MeasureUnchangedReingestEmbeddingCallsAsync();
        Assert.NotNull(calls);
        Assert.True(calls > 0, $"Expected > 0 embedding calls when hash-skip is broken, got {calls}.");
    }

    private static string ResolveDatasetPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "eval", "golden-dataset.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("eval/golden-dataset.json not found");
    }

    private sealed class FabricatedChatClient(bool returnValidJudgeJson) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var last = messages.LastOrDefault()?.Text ?? string.Empty;
            if (last.Contains("Respond ONLY with JSON", StringComparison.Ordinal))
            {
                var reply = returnValidJudgeJson ? "{\"score\": 0.4}" : "Looks fine to me.";
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, reply)));
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Fabricated answer with no citations.")));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class LeakyRetrievalProbe : IEvalRetrievalProbe
    {
        public IReadOnlyList<EvalRetrievedChunk> Retrieve(string questionId, IReadOnlySet<string> callerPrincipals, int topK) =>
            [new EvalRetrievedChunk("samples/knowledge/restricted-vendor-quote.md#0", "Confidential vendor pricing", 0.99)];
    }

    private sealed class UnexpectedCallReingestProbe : IEvalReingestProbe
    {
        public Task<int?> MeasureUnchangedReingestEmbeddingCallsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<int?>(1);
    }

    private sealed class OutOfRangeCitationChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Answer citing [1] and [999].")));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class OverflowCitationChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Answer citing [1] and [2147483648].")));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubUnitEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var vec = new float[1024];
            vec[0] = 1.0f;
            var list = values.Select(_ => new Embedding<float>(vec)).ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ForceOutdatedDocumentRepository(Hemou.Domain.Knowledge.IDocumentRepository inner)
        : Hemou.Domain.Knowledge.IDocumentRepository
    {
        public Task<Hemou.Domain.Knowledge.Document?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            inner.GetAsync(id, cancellationToken);

        public async Task<Hemou.Domain.Knowledge.Document?> GetBySourceAndExternalIdAsync(string source, string externalId, CancellationToken cancellationToken = default)
        {
            var doc = await inner.GetBySourceAndExternalIdAsync(source, externalId, cancellationToken);
            doc?.MarkOutdated();
            return doc;
        }

        public Task<Hemou.Domain.Knowledge.Document> ReloadFreshAsync(Hemou.Domain.Knowledge.Document document, CancellationToken cancellationToken = default) =>
            inner.ReloadFreshAsync(document, cancellationToken);

        public Task<IReadOnlyList<Hemou.Domain.Knowledge.Document>> ListForReprocessAsync(string? source, bool onlyOutdated, CancellationToken cancellationToken = default) =>
            inner.ListForReprocessAsync(source, onlyOutdated, cancellationToken);

        public Task<IReadOnlyList<Hemou.Domain.Knowledge.Document>> ListBySourceAsync(string source, CancellationToken cancellationToken = default) =>
            inner.ListBySourceAsync(source, cancellationToken);

        public Task<IReadOnlyList<Hemou.Domain.Knowledge.Document>> ListChildrenAsync(Guid parentDocumentId, CancellationToken cancellationToken = default) =>
            inner.ListChildrenAsync(parentDocumentId, cancellationToken);

        public Task<IReadOnlyList<Hemou.Domain.Knowledge.Document>> ListByRevisionGroupAsync(Guid revisionGroupId, CancellationToken cancellationToken = default) =>
            inner.ListByRevisionGroupAsync(revisionGroupId, cancellationToken);

        public void Add(Hemou.Domain.Knowledge.Document document) => inner.Add(document);
        public void Remove(Hemou.Domain.Knowledge.Document document) => inner.Remove(document);
    }
}
