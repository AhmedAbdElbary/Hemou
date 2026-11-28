using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Evaluation;
using Hemou.Domain.Evaluation;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Evaluation;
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
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m6_eval_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = _dbName
        }.ConnectionString;

        var config = new ConfigurationBuilder()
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
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouRetrieval(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouEvaluation(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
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
        Assert.False(run.RegressionDetected);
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
    public async Task FullEvalRun_MarksJudgeScoresAsDiagnostic()
    {
        var opts = _provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<EvaluationOptions>>();
        var runner = new EvaluationRunner(opts, new StubJudgeChatClient());

        var run = await runner.ExecuteAsync(EvalMode.Full);
        var metrics = System.Text.Json.JsonSerializer.Deserialize<EvalMetrics>(run.MetricsJson)!;
        var judge = metrics.Find("llm_judge_score");
        var faithfulness = metrics.Find("faithfulness");

        Assert.NotNull(judge);
        Assert.Equal(MetricOutcome.Diagnostic, judge.Outcome);
        Assert.NotNull(faithfulness);
        Assert.Equal(MetricOutcome.Diagnostic, faithfulness.Outcome);
    }

    private sealed class StubJudgeChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Grounded answer.")));

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
