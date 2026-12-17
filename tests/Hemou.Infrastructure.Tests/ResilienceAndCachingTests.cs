using Hemou.Application.Admin;
using Hemou.Application.Admin.Commands;
using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Resilience;
using Hemou.SharedKernel;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class ResilienceAndCachingTests
{
    [Fact]
    public async Task BoundedEmbeddingCache_CachesByModelProfileHash_AndEvictsAtCapacity()
    {
        var inner = new CountingEmbeddingService();
        var cache = new BoundedEmbeddingCache(
            inner,
            new FakeProfileProvider(),
            Options.Create(new CachingOptions { EmbeddingCacheMaxEntries = 2 }));

        // First call computes 2 entries
        var r1 = await cache.EmbedAsync(["alpha", "beta"], "docs");
        Assert.Equal(1, r1.CallCount);
        Assert.Equal(1, inner.TotalCalls);

        // Repeat call hits cache -> 0 inner calls
        var r2 = await cache.EmbedAsync(["alpha", "beta"], "docs");
        Assert.Equal(0, r2.CallCount);
        Assert.Equal(1, inner.TotalCalls);

        // Third distinct entry evicts one old entry (MaxEntries = 2)
        await cache.EmbedAsync(["gamma"], "docs");
        Assert.Equal(2, inner.TotalCalls);
    }

    [Fact]
    public async Task PollyCircuitBreaker_OpensAfterFailures_AndShortCircuitsSubsequentCalls()
    {
        var pipelines = new HemouResiliencePipelines(Options.Create(new ResilienceOptions
        {
            RetryCount = 0,
            BaseDelayMs = 10,
            CircuitBreakerFailureRatio = 0.5,
            BreakDurationSeconds = 30,
            RequestTimeoutSeconds = 5
        }));

        var failingInner = new FailingEmbeddingService();
        var cache = new BoundedEmbeddingCache(
            failingInner,
            new FakeProfileProvider(),
            Options.Create(new CachingOptions { EmbeddingCacheMaxEntries = 10 }),
            pipelines);

        for (var i = 0; i < 3; i++)
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => cache.EmbedAsync([$"q{i}"], "docs"));
        }

        // Circuit is now open -> BrokenCircuitException without invoking inner service!
        var callsBefore = failingInner.Calls;
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => cache.EmbedAsync(["q_after"], "docs"));
        Assert.Contains("BrokenCircuit", ex.GetType().Name);
        Assert.Equal(callsBefore, failingInner.Calls);
    }

    [Fact]
    public async Task HybridSearchQueryHandler_OnEmbeddingOutage_DegradesToKeywordOnlyFtsWithZeroVectorCalls()
    {
        var readStore = new RecordingReadStore();
        var handler = new HybridSearchQueryHandler(
            new FixedQueryRouter(),
            new FailingEmbeddingService(),
            readStore,
            new FixedSettingsProvider(),
            new RrfFusionRanker(),
            new PassthroughReranker());

        var result = await handler.Handle(
            new HybridSearchQuery("centrifugal pump", ["group:eng"], TopK: 5),
            CancellationToken.None);

        Assert.Single(result.Hits);
        Assert.Equal("Centrifugal pump P-101 maintenance", result.Hits[0].Content);
        Assert.NotNull(readStore.LastRequest);
        Assert.Empty(readStore.LastRequest!.QueryEmbedding);
    }

    [Fact]
    public async Task AclAwareRetrievalCache_InvalidatesImmediatelyOnAclRevocation()
    {
        var retrievalCache = new AclAwareRetrievalCache(Options.Create(new CachingOptions
        {
            RetrievalCacheEnabled = true,
            RetrievalCacheTtlSeconds = 60
        }));

        var docId = Guid.NewGuid();
        var doc = Document.StoreAtL0(
            docId,
            "docs-dev",
            "secret.md",
            "Secret",
            "secret.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            ByteSize.From(100),
            BlobHash.Parse(new string('a', 64)),
            ContentHash.Parse(new string('b', 64)),
            AccessControlList.Create([Principal.Parse("group:eng")]));

        var hit = new HybridSearchHitDto(
            Guid.NewGuid(),
            docId,
            0,
            "Secret content",
            new ChunkLocatorDto(1, null, null, null, null, null, null, null, null, null),
            "Secret",
            "Generic",
            null,
            true,
            "docs-dev",
            null,
            0.85,
            0.9,
            null);

        Assert.True(retrievalCache.TrySet("secret", ["group:eng"], "||False|", "docs", "embed", "1024:1", retrievalCache.CurrentEpoch, new HybridSearchResult([hit], false, false, false)));
        Assert.True(retrievalCache.TryGet("secret", ["group:eng"], "||False|", "docs", "embed", "1024:1", out var cached));
        Assert.Single(cached!.Hits);

        // Different indexVersion or principal cannot hit cache entry
        Assert.False(retrievalCache.TryGet("secret", ["group:eng"], "||False|", "docs", "embed", "1024:2", out _));
        Assert.False(retrievalCache.TryGet("secret", ["group:sales"], "||False|", "docs", "embed", "1024:1", out _));

        // Revoke ACL via CacheInvalidatingRetrievalProjectionWriter -> invalidates cache immediately (0 stale leaks)
        var writer = new CacheInvalidatingRetrievalProjectionWriter(new NoOpWriter(), retrievalCache);
        var aclHandler = new UpdateDocumentAclOverrideHandler(
            new SingleDocRepo(doc),
            writer,
            NullLogger<UpdateDocumentAclOverrideHandler>.Instance);

        var res = await aclHandler.Handle(
            new UpdateDocumentAclOverrideCommand(docId, ["group:admin"], "admin-user"),
            CancellationToken.None);
        Assert.True(res.IsSuccess);

        Assert.False(retrievalCache.TryGet("secret", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));
    }

    [Fact]
    public async Task RetrievalCache_InvalidatesOnAdminSourceAclRevocation_AndDocumentReprocess()
    {
        var cache = new AclAwareRetrievalCache(Options.Create(new CachingOptions
        {
            RetrievalCacheEnabled = true,
            RetrievalCacheTtlSeconds = 60
        }));

        var sampleResult = new HybridSearchResult([], false, false, false);

        // (1) Revoking a principal via UpsertAdminSourceHandler -> 0 stale hits
        Assert.True(cache.TrySet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", cache.CurrentEpoch, sampleResult));
        Assert.True(cache.TryGet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));

        var sourceHandler = new UpsertAdminSourceHandler(
            new FakeAdminRepo(),
            new NoOpSnapshotProvider(),
            new FakeUow(cache),
            new FakeOutbox(),
            cache);

        var srcRes = await sourceHandler.Handle(
            new UpsertAdminSourceCommand(
                "docs-dev",
                new AdminSourceDto("docs-dev", "Document", ".", "docs", ["group:admin"], true, DateTimeOffset.UtcNow),
                "admin-1"),
            CancellationToken.None);
        Assert.True(srcRes.IsSuccess);
        Assert.False(cache.TryGet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));

        // (2) Reprocessing / deleting / revision flip via CacheInvalidatingRetrievalProjectionWriter -> 0 stale hits
        var writer = new CacheInvalidatingRetrievalProjectionWriter(new NoOpWriter(), cache);
        Assert.True(cache.TrySet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", cache.CurrentEpoch, sampleResult));
        await writer.ReplaceDocumentChunksAsync(Guid.NewGuid(), [], ["group:eng"], "docs");
        Assert.False(cache.TryGet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));

        Assert.True(cache.TrySet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", cache.CurrentEpoch, sampleResult));
        await writer.UpdateRevisionStatusAsync([Guid.NewGuid()], false);
        Assert.False(cache.TryGet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));

        Assert.True(cache.TrySet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", cache.CurrentEpoch, sampleResult));
        await writer.DeleteDocumentChunksAsync(Guid.NewGuid());
        Assert.False(cache.TryGet("pump", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));
    }

    [Fact]
    public async Task RetrievalCache_CommitInvalidateRace_LatePublishWithStaleEpochIsRejected()
    {
        var cache = new AclAwareRetrievalCache(Options.Create(new CachingOptions
        {
            RetrievalCacheEnabled = true,
            RetrievalCacheTtlSeconds = 60
        }));

        var revokedResult = new HybridSearchResult([], false, false, false);
        var startEpoch = cache.CurrentEpoch;

        // Simulate concurrent ACL revocation committing and bumping epoch from N -> N+1 while query was in flight
        var writer = new CacheInvalidatingRetrievalProjectionWriter(new NoOpWriter(), cache);
        var uow = new HookedCommitUow(
            onBeforeCommit: () => { },
            onAfterCommit: () => cache.InvalidateAll());

        await uow.BeginAsync();
        await writer.UpdateDocumentAclAsync(Guid.NewGuid(), ["group:admin"]);
        await uow.CommitAsync();

        // Delayed TrySet with stale startEpoch N must be rejected and NOT stored
        var stored = cache.TrySet("race-q", ["group:eng"], "||False|", "docs", "embed", "1024:1", startEpoch, revokedResult);
        Assert.False(stored);
        Assert.False(cache.TryGet("race-q", ["group:eng"], "||False|", "docs", "embed", "1024:1", out _));
    }

    [Fact]
    public async Task ChatPipeline_ProductionAiComposition_RetriesAndOpensCircuitBreaker()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:ChatProvider"] = "GitHubCopilot",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Resilience:RetryCount"] = "1",
                ["Hemou:Resilience:BaseDelayMs"] = "10",
                ["Hemou:Resilience:CircuitBreakerFailureRatio"] = "0.5",
                ["Hemou:Resilience:BreakDurationSeconds"] = "30",
                ["Hemou:Resilience:RequestTimeoutSeconds"] = "5"
            })
            .Build();

        var flakyBridge = new FlakyCopilotBridge();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IUserTokenAccessor>(new DummyTokenAccessor());
        services.AddHemouResilience(config);
        services.AddHemouAi(config);
        services.AddSingleton<ICopilotSdkChatBridge>(flakyBridge);

        using var sp = services.BuildServiceProvider();
        var chatClient = sp.GetRequiredService<IChatClient>();

        // Succeeds on retry (attempt 1 fails with HttpRequestException, attempt 2 succeeds)
        var okResp = await chatClient.GetResponseAsync([new ChatMessage(ChatRole.User, "Hello")]);
        Assert.Equal("Recovered after retry", okResp.Text);
        Assert.Equal(2, flakyBridge.Calls);

        // Now force continuous failures -> circuit breaker opens and short-circuits
        flakyBridge.AlwaysFail = true;
        for (var i = 0; i < 3; i++)
            await Assert.ThrowsAnyAsync<Exception>(() => chatClient.GetResponseAsync([new ChatMessage(ChatRole.User, "Fail")]));

        var callsBeforeOpen = flakyBridge.Calls;
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => chatClient.GetResponseAsync([new ChatMessage(ChatRole.User, "Blocked")]));
        Assert.Contains("BrokenCircuit", ex.GetType().Name);
        Assert.Equal(callsBeforeOpen, flakyBridge.Calls);
    }

    [Fact]
    public async Task ResilientChatClient_StreamingSecondChunkHangsPastTimeout_CancelsWholeStream()
    {
        var opts = Options.Create(new ResilienceOptions
        {
            RetryCount = 0,
            BaseDelayMs = 10,
            CircuitBreakerFailureRatio = 0.5,
            BreakDurationSeconds = 30,
            RequestTimeoutSeconds = 1
        });
        var pipelines = new HemouResiliencePipelines(opts);
        var resilientClient = new ResilientChatClient(new HangingSecondChunkChatClient(), pipelines, opts);

        var received = new List<string>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in resilientClient.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Hi")]))
            {
                if (!string.IsNullOrEmpty(update.Text))
                    received.Add(update.Text);
            }
        });

        Assert.Equal(["chunk-1"], received);
    }

    private sealed class HangingSecondChunkChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, "chunk-1");
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, "chunk-2");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class DummyTokenAccessor : IUserTokenAccessor
    {
        public string? GetAccessToken() => "test-token";
    }

    private sealed class FlakyCopilotBridge : ICopilotSdkChatBridge
    {
        public int Calls { get; private set; }
        public bool AlwaysFail { get; set; }

        public async IAsyncEnumerable<ChatResponseUpdate> StreamChatAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options,
            string? userBearerToken,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Calls++;
            await Task.Yield();
            if (AlwaysFail || Calls == 1)
                throw new HttpRequestException("Transient chat failure");

            yield return new ChatResponseUpdate(ChatRole.Assistant, "Recovered after retry");
        }
    }

    private sealed class CountingEmbeddingService : IBatchEmbeddingService
    {
        public int TotalCalls { get; private set; }
        public Task<EmbeddingBatchResult> EmbedAsync(IReadOnlyList<string> texts, string profileName, CancellationToken cancellationToken = default)
        {
            TotalCalls++;
            var vectors = texts.Select(_ => new float[] { 1f, 0f, 0f, 0f }).ToList();
            return Task.FromResult(new EmbeddingBatchResult(vectors, 1));
        }
    }

    private sealed class FailingEmbeddingService : IBatchEmbeddingService
    {
        public int Calls { get; private set; }
        public Task<EmbeddingBatchResult> EmbedAsync(IReadOnlyList<string> texts, string profileName, CancellationToken cancellationToken = default)
        {
            Calls++;
            throw new HttpRequestException("Embedding service down");
        }
    }

    private sealed class FakeProfileProvider : IIndexProfileProvider
    {
        private static readonly IndexProfileDescriptor Profile = new("docs", "qwen3-embedding:0.6b", 4, "english", 400, 600, 50);
        public IndexProfileDescriptor Get(string name) => Profile;
        public IReadOnlyList<IndexProfileDescriptor> ListAll() => [Profile];
    }

    private sealed class RecordingReadStore : IHybridSearchReadStore
    {
        public HybridReadStoreRequest? LastRequest { get; private set; }

        public Task<HybridCandidateBatch> SearchCandidatesAsync(HybridReadStoreRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            var ftsHit = new RetrievalCandidate(
                Guid.NewGuid(),
                Guid.NewGuid(),
                0,
                "Centrifugal pump P-101 maintenance",
                new ChunkLocator(1),
                "Pump Manual",
                "Generic",
                null,
                true,
                "docs-dev",
                null,
                0.85,
                0.85,
                null);
            return Task.FromResult(new HybridCandidateBatch([], [ftsHit], false));
        }
    }

    private sealed class FixedQueryRouter : IQueryRouter
    {
        public Task<QueryRoutingPlan> RouteAsync(
            string query,
            RetrievalFilter? filter,
            IReadOnlyCollection<string>? scopeOverride,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new QueryRoutingPlan(["docs"], filter ?? RetrievalFilter.Default, RoutingReason.Fallback));
    }

    private sealed class FixedSettingsProvider : IRetrievalSettingsProvider
    {
        public ProfileRetrievalSettings GetForProfile(string profileName) =>
            new(0.5, 0.5, 60, 20, 10, "strict_order", 1000, 40);

        public int GetStructuredMaxRows() => 100;

        public RouterBranchSettings GetRouterBranchSettings() => new(3, 20);
    }

    private sealed class PassthroughReranker : IReranker
    {
        public Task<RerankOutcome> RerankAsync(string query, IReadOnlyList<RetrievalCandidate> candidates, int topK, CancellationToken cancellationToken = default) =>
            Task.FromResult(new RerankOutcome(candidates.Take(topK).ToArray(), false, false));
    }

    private sealed class SingleDocRepo(Document doc) : IDocumentRepository
    {
        public Task<Document?> GetAsync(Guid id, CancellationToken cancellationToken = default) => Task.FromResult<Document?>(id == doc.Id ? doc : null);
        public Task<Document?> GetBySourceAndExternalIdAsync(string source, string externalId, CancellationToken cancellationToken = default) => Task.FromResult<Document?>(null);
        public Task<IReadOnlyList<Document>> ListBySourceAsync(string source, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Document>>([]);
        public Task<IReadOnlyList<Document>> ListByRevisionGroupAsync(Guid revisionGroupId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Document>>([]);
        public Task<IReadOnlyList<Document>> ListChildrenAsync(Guid parentDocumentId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Document>>([]);
        public Task<IReadOnlyList<Document>> ListForReprocessAsync(string? source, bool onlyOutdated, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<Document>>([]);
        public Task<Document> ReloadFreshAsync(Document document, CancellationToken cancellationToken = default) => Task.FromResult(document);
        public void Add(Document document) { }
        public void Remove(Document document) { }
    }

    private sealed class NoOpWriter : IRetrievalProjectionWriter
    {
        public Task ReplaceDocumentChunksAsync(Guid documentId, IReadOnlyList<ChunkProjectionInput> chunks, IReadOnlyCollection<string> allowedPrincipals, string profileName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateDocumentAclAsync(Guid documentId, IReadOnlyCollection<string> allowedPrincipals, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpdateRevisionStatusAsync(IReadOnlyCollection<Guid> documentIds, bool isCurrentRevision, string? documentType = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteDocumentChunksAsync(Guid documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpsertDocumentMetadataAsync(DocumentMetadataProjectionInput metadata, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task DeleteDocumentMetadataAsync(Guid documentId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class FakeAdminRepo : IAdminConfigurationRepository
    {
        public Task<(AdminSourceDto Dto, bool Changed)> UpsertSourceAsync(string name, AdminSourceDto dto, CancellationToken ct = default) => Task.FromResult((dto with { Name = name }, true));
        public Task<(AdminJobDto? Job, int StatusCode, string? Error)> RetryJobAsync(Guid id, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(AdminFormatDto Dto, bool Changed)> UpsertFormatAsync(string name, AdminFormatDto dto, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(AdminDocumentTypeDto Dto, bool Changed)> UpsertDocumentTypeAsync(string name, AdminDocumentTypeDto dto, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(AdminTemplateDto Dto, bool Changed)> UpsertTemplateAsync(string id, AdminTemplateDto dto, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(AdminIndexProfileDto Dto, bool Changed)> UpsertIndexProfileAsync(string name, AdminIndexProfileDto dto, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(AdminAiProviderDto Dto, bool Changed)> UpsertAiProviderAsync(string id, AdminAiProviderUpsertRequest req, CancellationToken ct = default) => throw new NotImplementedException();
        public Task<(AdminSettingsDto Dto, bool Changed)> UpdateSettingsAsync(AdminSettingsDto dto, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class NoOpSnapshotProvider : IAdminConfigurationSnapshotProvider
    {
        public AdminConfigurationSnapshot Current { get; } = new(1, [], [], [], [], null);
        public Task RefreshAsync(CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeUow(IRetrievalCache cache) : IUnitOfWork
    {
        public Task BeginAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task CommitAsync(CancellationToken cancellationToken = default) { cache.InvalidateAll(); return Task.CompletedTask; }
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents() => [];
    }

    private sealed class HookedCommitUow(Action onBeforeCommit, Action onAfterCommit) : IUnitOfWork
    {
        public Task BeginAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);
        public Task CommitAsync(CancellationToken cancellationToken = default) { onBeforeCommit(); onAfterCommit(); return Task.CompletedTask; }
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents() => [];
    }

    private sealed class FakeOutbox : IIntegrationEventOutbox
    {
        public void Enqueue(IIntegrationEvent integrationEvent) { }
        public IReadOnlyList<IIntegrationEvent> Drain() => [];
        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
