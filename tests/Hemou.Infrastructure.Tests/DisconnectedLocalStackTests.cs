using System.Diagnostics;
using System.Text;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Deployment;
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
using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OllamaSharp;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class DisconnectedLocalStackTests(PostgresContainerFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-offline-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public void DisconnectedProfile_HasZeroHostedCredentials_AndNumCtx4096()
    {
        var config = new ConfigurationBuilder()
            .AddJsonFile("appsettings.json", optional: true)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:ChatProvider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Chat:ContextWindowTokens"] = "4096"
            })
            .Build();

        Assert.Equal("Ollama", config["Hemou:Ai:Provider"]);
        Assert.Null(config["Hemou:Ai:ApiKey"]);
        Assert.Equal("4096", config["Hemou:Chat:ContextWindowTokens"]);

        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        var workingSetGb = proc.WorkingSet64 / (1024.0 * 1024.0 * 1024.0);
        Assert.True(workingSetGb < 16.0, $"Process memory ({workingSetGb:F2} GB) exceeded 16 GB host budget.");
    }

    [Fact]
    [Trait("Category", "LocalStack")]
    public async Task DisconnectedOllama_CpuOnly_NumCtx4096_CompletesEndToEndWithZeroOutboundCalls()
    {
        Directory.CreateDirectory(_tempRoot);
        var dbOptions = Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString });
        var safetyOptions = Options.Create(new DatabaseSafetyOptions());
        var deploymentOptions = Options.Create(new DeploymentOptions());
        new DbMigrationRunner(
            dbOptions,
            NullLogger<DbMigrationRunner>.Instance,
            new DatabasePreflightChecker(dbOptions, safetyOptions, deploymentOptions),
            new PreMigrationBackupGate(safetyOptions, TimeProvider.System)).RunMigrations();

        using var guardHandler = new LoopbackOnlyHttpHandler();
        using var ollamaHttp = new HttpClient(guardHandler)
        {
            BaseAddress = new Uri("http://127.0.0.1:11434"),
            Timeout = TimeSpan.FromMinutes(3)
        };

        IEmbeddingGenerator<string, Embedding<float>> embedder = new OllamaApiClient(ollamaHttp, "qwen3-embedding:0.6b");
        IChatClient chatClient = new OllamaApiClient(ollamaHttp, "llama3.2:3b");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:ChatProvider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:BlobStore:Provider"] = "LocalFileSystem",
                ["Hemou:BlobStore:LocalRootPath"] = Path.Combine(_tempRoot, "blobs"),
                ["Hemou:Formats:DefaultMaxBytes"] = "52428800",
                ["Hemou:Formats:ParseTimeoutSeconds"] = "30",
                ["Hemou:Formats:MaxPages"] = "100",
                ["Hemou:Formats:SniffHeadBytes"] = "512",
                ["Hemou:Formats:Rules:0:Name"] = "text",
                ["Hemou:Formats:Rules:0:Extensions:0"] = ".txt",
                ["Hemou:Formats:Rules:0:MimeTypes:0"] = "text/plain",
                ["Hemou:Formats:Rules:0:Enabled"] = "true",
                ["Hemou:Formats:Rules:0:ParserName"] = "PlainText",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "1024",
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "600",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:VectorWeight"] = "0.5",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:FtsWeight"] = "0.5",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:RrfK"] = "60",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:CandidateLimit"] = "20",
                ["Hemou:Knowledge:IndexProfiles:docs:Retrieval:FinalTopK"] = "5",
                ["Hemou:Retrieval:Reranker:Enabled"] = "false",
                ["Hemou:Ingestion:EnableWorker"] = "false",
                ["Hemou:DocumentIntelligence:Classification:EnableLlmFallback"] = "false",
                ["Hemou:DocumentIntelligence:Extraction:EnableLlmFallback"] = "false"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouKnowledgeStorage(config);
        services.AddHemouKnowledgeFormats(config);
        services.AddHemouKnowledgeParsing(config);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeClassification(config);
        services.AddHemouKnowledgeExtraction(config);
        services.AddHemouKnowledgeRevisions(config);
        services.AddHemouKnowledgeChunking(config);
        services.AddHemouKnowledgeIngestion(config);
        services.AddHemouRetrieval(config);

        services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
        services.AddSingleton(embedder);
        services.RemoveAll<IChatClient>();
        services.AddSingleton(chatClient);

        await using var provider = services.BuildServiceProvider();

        var src = new IngestionSourceDescriptor("offline-src", KnowledgeSourceKind.Document, _tempRoot, "docs", ["group:offline"]);
        const string content = "Centrifugal pump P-101 offline local stack verification fixture.";

        // 1. Real ingestion + real Ollama qwen3-embedding:0.6b -> Postgres
        using (var scope = provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            await svc.IngestFileAsync(
                new IngestFileItem("offline-p101.txt", "offline-p101.txt", () => new MemoryStream(Encoding.UTF8.GetBytes(content))),
                src);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // 2. Real Postgres HybridSearchQueryHandler retrieves the ingested chunk
        HybridSearchResult searchRes;
        using (var scope = provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            searchRes = await mediator.Send(
                new HybridSearchQuery("Centrifugal pump P-101", ["group:offline"], TopK: 5));
        }

        Assert.Contains(searchRes.Hits, h => h.Content.Contains("P-101", StringComparison.Ordinal));

        // 3. Real offline Ollama /api/chat (llama3.2:3b, CPU-only, num_ctx=4096) returns non-empty response
        var chatOptions = new ChatOptions
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { ["num_ctx"] = 4096, ["num_gpu"] = 0 }
        };
        var chatResponse = await chatClient.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, "Answer concisely using the provided context."),
                new ChatMessage(ChatRole.User, $"Context: {searchRes.Hits[0].Content}\nQuestion: Which pump is mentioned?")
            ],
            chatOptions);
        Assert.False(string.IsNullOrWhiteSpace(chatResponse.Text));
        Assert.Empty(guardHandler.BlockedHosts);

        var proc = Process.GetCurrentProcess();
        proc.Refresh();
        Assert.True(proc.WorkingSet64 < 16L * 1024 * 1024 * 1024);
    }

    private sealed class LoopbackOnlyHttpHandler : DelegatingHandler
    {
        public LoopbackOnlyHttpHandler() : base(new HttpClientHandler()) { }
        public List<string> BlockedHosts { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var host = request.RequestUri?.Host ?? string.Empty;
            if (!string.Equals(host, "127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                BlockedHosts.Add(host);
                throw new InvalidOperationException($"Blocked outbound non-loopback HTTP call to '{request.RequestUri}'.");
            }

            return base.SendAsync(request, cancellationToken);
        }
    }
}
