using System.Collections.Concurrent;
using System.Text.Json;
using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MultiProfileRouterAclIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string DocsModel = "model-docs-a";
    private const string CodeModel = "model-code-b";
    private const string ApiModel = "model-api-c";
    private const int DocsDims = 1024;
    private const int CodeDims = 768;
    private const string AmbiguousQuery = "Tell me about refunds";

    private string _dbName = null!;
    private string _connectionString = null!;
    private string _tempRoot = null!;
    private ServiceProvider _provider = null!;
    private RecordingModelEmbeddingGenerator _embeddingGenerator = null!;
    private Guid _docId;
    private Guid _codeUnitId;
    private Guid _contractId;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m9_router_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;
        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-m9-router-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = DocsModel,
                ["Hemou:Ai:EmbeddingDimensions"] = DocsDims.ToString(),
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = DocsModel,
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = DocsDims.ToString(),
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Knowledge:IndexProfiles:code:EmbeddingModel"] = CodeModel,
                ["Hemou:Knowledge:IndexProfiles:code:EmbeddingDimensions"] = CodeDims.ToString(),
                ["Hemou:Knowledge:IndexProfiles:code:FullTextConfig"] = "simple",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:TargetTokens"] = "300",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:OverlapTokens"] = "40",
                ["Hemou:Knowledge:IndexProfiles:api_specs:EmbeddingModel"] = ApiModel,
                ["Hemou:Knowledge:IndexProfiles:api_specs:EmbeddingDimensions"] = CodeDims.ToString(),
                ["Hemou:Knowledge:IndexProfiles:api_specs:FullTextConfig"] = "simple",
                ["Hemou:Knowledge:IndexProfiles:api_specs:Chunking:TargetTokens"] = "300",
                ["Hemou:Knowledge:IndexProfiles:api_specs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:api_specs:Chunking:OverlapTokens"] = "0",
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(_tempRoot, "ws"),
                ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(_tempRoot, "snaps")
            })
            .Build();

        _embeddingGenerator = new RecordingModelEmbeddingGenerator(model => model == DocsModel ? DocsDims : CodeDims);

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouKnowledgeChunking(config);
        services.AddHemouRetrieval(config);
        services.AddHemouSoftwareKnowledge(config);
        services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator<string, Embedding<float>>>(_embeddingGenerator));

        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();

        await SeedRestrictedChunksAsync();
        _embeddingGenerator.RecordedCalls.Clear();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
                new { dbName = _dbName });
            await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
        }

        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Auto_fallback_queries_every_profile_but_unauthorized_principal_gets_no_hits()
    {
        var result = await SearchAsync(["user:outsider"]);

        Assert.Empty(result.Hits);
        Assert.Equal(
            [ApiModel, CodeModel, DocsModel],
            _embeddingGenerator.RecordedCalls.Select(c => c.ModelId).Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData("role:finance", "docs")]
    [InlineData("role:dev", "code")]
    [InlineData("role:partner", "api_specs")]
    public async Task Partially_authorized_principal_sees_only_its_profile(string principal, string expectedProfile)
    {
        var result = await SearchAsync([principal]);

        var hit = Assert.Single(result.Hits);
        Assert.Equal(expectedProfile, hit.IndexProfile);
    }

    [Fact]
    public async Task Authorized_principal_gets_fused_hits_with_profile_provenance()
    {
        var result = await SearchAsync(["role:finance", "role:dev", "role:partner"]);

        Assert.Equal(["api_specs", "code", "docs"], result.Hits.Select(h => h.IndexProfile).Order(StringComparer.Ordinal).ToArray());

        var docs = result.Hits.Single(h => h.IndexProfile == "docs");
        Assert.Equal(_docId, docs.DocumentId);
        Assert.Null(docs.CodeLocator);
        Assert.Null(docs.ApiLocator);

        var code = result.Hits.Single(h => h.IndexProfile == "code");
        Assert.NotNull(code.CodeLocator);
        Assert.Equal("src/RefundHandler.cs", code.CodeLocator!.Path);

        var api = result.Hits.Single(h => h.IndexProfile == "api_specs");
        Assert.NotNull(api.ApiLocator);
        Assert.Equal(_contractId, api.ApiLocator!.ContractId);
        Assert.Equal("refund-api.yaml", api.ApiLocator.RelativePath);
        Assert.Equal("POST", api.ApiLocator.Method);
        Assert.Equal("/api/v1/refunds", api.ApiLocator.PathOrTopic);
    }

    private async Task<HybridSearchResult> SearchAsync(IReadOnlyCollection<string> principals)
    {
        await using var scope = _provider.CreateAsyncScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        return await sender.Send(new HybridSearchQuery(AmbiguousQuery, principals));
    }

    private async Task SeedRestrictedChunksAsync()
    {
        _docId = Guid.NewGuid();
        var batchService = _provider.GetRequiredService<IBatchEmbeddingService>();
        var docEmbedding = await batchService.EmbedAsync(["Refunds policy: refunds are approved within 14 days."], "docs");

        await using (var scope = _provider.CreateAsyncScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();
            await uow.BeginAsync();
            await writer.UpsertDocumentMetadataAsync(
                new DocumentMetadataProjectionInput(_docId, "Refund Policy", "Generic", "sharepoint", null, true, ["role:finance"], new Dictionary<string, string>()));
            await writer.ReplaceDocumentChunksAsync(
                _docId,
                [new ChunkProjectionInput(0, "Refunds policy: refunds are approved within 14 days.", docEmbedding.Vectors[0], 10, new ChunkLocatorDto(PageNumber: 1))],
                ["role:finance"],
                "docs");
            await uow.CommitAsync();
        }

        _codeUnitId = Guid.NewGuid();
        var codeEvent = new CodeUnitIndexedV1(
            Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr-code", _codeUnitId, Guid.NewGuid(), "billing-service",
            "src/RefundHandler.cs", new string('d', 40), "csharp", ["role:dev"], AclVersion: 1,
            Chunks: [new CodeUnitChunkPayloadV1(0, "billing-service · src/RefundHandler.cs · class RefundHandler\npublic sealed class RefundHandler { /* refunds */ }", 20, 1, 1, "RefundHandler")]);
        var codeConsumer = _provider.GetServices<IOutboxConsumer>().OfType<CodeKnowledgeOutboxConsumer>().Single();
        await codeConsumer.ConsumeAsync(ToOutboxRecord(1, CodeUnitIndexedV1.EventTypeName, codeEvent));

        _contractId = Guid.NewGuid();
        var apiEvent = new ApiContractIndexedV1(
            Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr-api", _contractId, null, "billing-service",
            "refund-api.yaml", new string('a', 40), "OpenApi", "3.0.3", "1.0.0", "Refunds", new string('b', 64), new string('c', 64),
            "[]", ["role:partner"], 1,
            [new ApiOperationPayloadV1("createRefund", "HttpEndpoint", "POST", "/api/v1/refunds", "Create refunds for an order", null, null, """{"kind":"unknown"}""")]);
        var apiConsumer = _provider.GetServices<IOutboxConsumer>().OfType<ApiContractsOutboxConsumer>().Single();
        await apiConsumer.ConsumeAsync(ToOutboxRecord(2, ApiContractIndexedV1.EventTypeName, apiEvent));

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var profiles = (await conn.QueryAsync<string>("SELECT index_profile FROM retrieval.chunks ORDER BY index_profile;")).ToArray();
        Assert.Equal(["api_specs", "code", "docs"], profiles);
    }

    private static OutboxMessageRecord ToOutboxRecord<TEvent>(long id, string eventType, TEvent evt) =>
        new(id, Guid.NewGuid(), DateTimeOffset.UtcNow, eventType, 1,
            JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)), null, 0);

    private sealed class RecordingModelEmbeddingGenerator(Func<string, int> dimsByModel)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        public ConcurrentQueue<(string ModelId, int Dims)> RecordedCalls { get; } = new();

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var modelId = options?.ModelId ?? "unknown";
            var dims = dimsByModel(modelId);
            RecordedCalls.Enqueue((modelId, dims));

            var embeddings = values.Select(_ =>
            {
                var vector = new float[dims];
                vector[0] = 1.0f;
                return new Embedding<float>(vector);
            }).ToList();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
