using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Retrieval;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hemou.Application.Tests;

public sealed class HybridSearchRouterHandlerTests
{
    private static readonly string[] Principals = ["user:alice", "group:engineering"];

    [Fact]
    public async Task Each_profile_is_embedded_with_its_own_model_and_searched_with_that_vector()
    {
        var harness = new Harness(["docs", "code", "api_specs"]);

        await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);

        Assert.Equal(["api_specs", "code", "docs"], harness.Embeddings.Calls.Select(c => c.Profile).Order().ToArray());
        foreach (var request in harness.ReadStore.Requests)
            Assert.Equal(FakeEmbeddingService.VectorFor(request.IndexProfile), request.QueryEmbedding);
    }

    [Fact]
    public async Task Caller_principals_and_profile_reach_every_branch_read()
    {
        var harness = new Harness(["docs", "code", "api_specs"]);

        await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);

        Assert.Equal(3, harness.ReadStore.Requests.Count);
        Assert.All(harness.ReadStore.Requests, r => Assert.Equal(Principals, r.CallerPrincipals));
        Assert.Equal(["api_specs", "code", "docs"], harness.ReadStore.Requests.Select(r => r.IndexProfile).Order().ToArray());
    }

    [Fact]
    public async Task Cross_profile_fusion_uses_ranks_not_raw_scores()
    {
        var harness = new Harness(["docs", "code"]);
        var docs1 = Candidate(0.11);
        var docs2 = Candidate(0.10);
        var code1 = Candidate(0.99);
        var code2 = Candidate(0.98);
        harness.ReadStore.Results["docs"] = [docs1, docs2];
        harness.ReadStore.Results["code"] = [code1, code2];

        var result = await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);

        // Raw-score ordering would be code1, code2, docs1, docs2; rank fusion interleaves by rank, ties broken by plan order.
        Assert.Equal([docs1.ChunkId, code1.ChunkId, docs2.ChunkId, code2.ChunkId], result.Hits.Select(h => h.ChunkId).ToArray());
        Assert.Equal(["docs", "code", "docs", "code"], result.Hits.Select(h => h.IndexProfile).ToArray());
    }

    [Fact]
    public async Task Multi_profile_branches_are_capped_by_per_profile_candidate_limit()
    {
        var harness = new Harness(["docs", "code"]);

        await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);

        Assert.All(harness.ReadStore.Requests, r => Assert.Equal(Harness.PerProfileCandidateLimit, r.CandidateLimit));
    }

    [Fact]
    public async Task Single_profile_plan_keeps_previous_behavior()
    {
        var harness = new Harness(["code"]);
        var first = Candidate(0.2);
        var second = Candidate(0.1);
        harness.ReadStore.Results["code"] = [first, second];

        var result = await harness.Handler.Handle(
            new HybridSearchQuery("refunds", Principals, IndexProfile: "code"),
            CancellationToken.None);

        Assert.Equal(["code"], harness.Router.LastScopeOverride);
        var request = Assert.Single(harness.ReadStore.Requests);
        Assert.Equal(Harness.ProfileCandidateLimit, request.CandidateLimit);
        Assert.Equal([first.ChunkId, second.ChunkId], result.Hits.Select(h => h.ChunkId).ToArray());
        Assert.All(result.Hits, h => Assert.Equal("code", h.IndexProfile));
    }

    [Fact]
    public async Task Scope_override_is_passed_to_the_router()
    {
        var harness = new Harness(["docs", "api_specs"]);

        await harness.Handler.Handle(
            new HybridSearchQuery("refunds", Principals, IndexProfile: "code", ScopeOverride: ["docs", "api_specs"]),
            CancellationToken.None);

        Assert.Equal(["docs", "api_specs"], harness.Router.LastScopeOverride);
    }

    [Fact]
    public async Task Branch_concurrency_is_bounded()
    {
        var harness = new Harness(["docs", "code", "api_specs"], maxConcurrentBranches: 1);
        harness.ReadStore.Delay = TimeSpan.FromMilliseconds(50);

        await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);

        Assert.Equal(1, harness.ReadStore.MaxObservedConcurrency);
        Assert.Equal(3, harness.ReadStore.Requests.Count);
    }

    [Fact]
    public async Task Failed_branch_is_skipped_and_remaining_profiles_are_fused()
    {
        var harness = new Harness(["docs", "code"]);
        var docs = Candidate(0.5);
        harness.ReadStore.Results["docs"] = [docs];
        harness.Embeddings.FailingProfiles.Add("code");

        var result = await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);

        Assert.Equal([docs.ChunkId], result.Hits.Select(h => h.ChunkId).ToArray());
    }

    [Fact]
    public async Task All_branches_failing_rethrows()
    {
        var harness = new Harness(["docs", "code"]);
        harness.Embeddings.FailingProfiles.Add("docs");
        harness.Embeddings.FailingProfiles.Add("code");

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await harness.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None));
    }

    [Fact]
    public async Task Missing_principals_short_circuit_before_routing()
    {
        var harness = new Harness(["docs", "code"]);

        var result = await harness.Handler.Handle(new HybridSearchQuery("refunds", []), CancellationToken.None);

        Assert.Empty(result.Hits);
        Assert.Equal(0, harness.Router.Calls);
        Assert.Empty(harness.ReadStore.Requests);
    }

    [Fact]
    public async Task Impact_intent_fuses_graph_evidence_as_an_additional_rank_only_list()
    {
        var expander = new FakeGraphExpander();
        var harness = new Harness(["code", "api_specs"], reason: RoutingReason.ImpactIntent, expander: expander);
        var code1 = Candidate(0.99);
        var code2 = Candidate(0.98);
        harness.ReadStore.Results["code"] = [code1, code2];

        var result = await harness.Handler.Handle(new HybridSearchQuery("what breaks if OrderPlaced changes", Principals), CancellationToken.None);

        Assert.Equal(1, expander.Calls);
        // Rank fusion: code rank 1, graph rank 1 (tie broken by list order), then code rank 2.
        Assert.Equal([code1.ChunkId, expander.Hit.ChunkId, code2.ChunkId], result.Hits.Select(h => h.ChunkId).ToArray());
        var graphHit = result.Hits[1];
        Assert.Equal(GraphImpactSummaryDto.EvidenceSource, graphHit.Source);
        Assert.Equal(expander.Hit.CodeLocator, graphHit.CodeLocator);
        Assert.NotNull(result.GraphImpact);
        Assert.Equal(expander.SeedId, result.GraphImpact.SeedNodeId);
        Assert.Equal(["order-service", "billing-service"], result.GraphImpact.AffectedServices);
    }

    [Fact]
    public async Task Impact_intent_single_profile_plan_also_fuses_graph_evidence()
    {
        var expander = new FakeGraphExpander();
        var harness = new Harness(["code"], reason: RoutingReason.ImpactIntent, expander: expander);
        harness.ReadStore.Results["code"] = [Candidate(0.5)];

        var result = await harness.Handler.Handle(new HybridSearchQuery("blast radius of OrderPlaced", Principals), CancellationToken.None);

        Assert.Contains(result.Hits, h => h.ChunkId == expander.Hit.ChunkId);
        Assert.NotNull(result.GraphImpact);
    }

    [Fact]
    public async Task Non_impact_plan_or_disabled_expander_does_not_call_graph()
    {
        var expander = new FakeGraphExpander();
        var fallback = new Harness(["code"], reason: RoutingReason.Fallback, expander: expander);
        var disabledExpander = new FakeGraphExpander { Enabled = false };
        var disabled = new Harness(["code"], reason: RoutingReason.ImpactIntent, expander: disabledExpander);

        var first = await fallback.Handler.Handle(new HybridSearchQuery("refunds", Principals), CancellationToken.None);
        var second = await disabled.Handler.Handle(new HybridSearchQuery("what breaks if OrderPlaced changes", Principals), CancellationToken.None);

        Assert.Equal(0, expander.Calls);
        Assert.Equal(0, disabledExpander.Calls);
        Assert.Null(first.GraphImpact);
        Assert.Null(second.GraphImpact);
    }

    private static RetrievalCandidate Candidate(double vectorScore) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            0,
            "content",
            new ChunkLocator(),
            "title",
            "Policy",
            null,
            true,
            "source",
            vectorScore,
            null);

    private sealed class Harness
    {
        public const int ProfileCandidateLimit = 100;
        public const int PerProfileCandidateLimit = 25;

        public Harness(
            IReadOnlyList<string> plannedProfiles,
            int maxConcurrentBranches = 3,
            RoutingReason reason = RoutingReason.Fallback,
            IGraphRagExpander? expander = null)
        {
            Router = new FakeRouter(plannedProfiles, reason);
            Handler = new HybridSearchQueryHandler(
                Router,
                Embeddings,
                ReadStore,
                new FakeSettings(maxConcurrentBranches),
                new RrfFusionRanker(),
                new PassThroughReranker(),
                NullLogger<HybridSearchQueryHandler>.Instance,
                expander);
        }

        public FakeRouter Router { get; }

        public FakeEmbeddingService Embeddings { get; } = new();

        public FakeReadStore ReadStore { get; } = new();

        public HybridSearchQueryHandler Handler { get; }
    }

    private sealed class FakeRouter(IReadOnlyList<string> profiles, RoutingReason reason) : IQueryRouter
    {
        public int Calls { get; private set; }

        public IReadOnlyCollection<string>? LastScopeOverride { get; private set; }

        public Task<QueryRoutingPlan> RouteAsync(
            string query,
            RetrievalFilter? filter,
            IReadOnlyCollection<string>? scopeOverride,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            LastScopeOverride = scopeOverride;
            return Task.FromResult(new QueryRoutingPlan(profiles, filter ?? RetrievalFilter.Default, reason));
        }
    }

    private sealed class FakeGraphExpander : IGraphRagExpander
    {
        public Guid SeedId { get; } = Guid.NewGuid();

        public HybridSearchHitDto Hit { get; } = new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            0,
            "order-service Publishes OrderPlaced (declared, confidence 0.90)",
            new ChunkLocatorDto(StartLine: 3, EndLine: 5),
            "order-service/contracts/order-placed-events.yaml",
            "code",
            "0123456789abcdef0123456789abcdef01234567",
            true,
            GraphImpactSummaryDto.EvidenceSource,
            null,
            null,
            0,
            null,
            new CodeChunkLocatorDto("order-service", "contracts/order-placed-events.yaml", "0123456789abcdef0123456789abcdef01234567", 3, 5, null),
            "code");

        public bool Enabled { get; set; } = true;

        public int Calls { get; private set; }

        public Task<GraphRagExpansion?> ExpandAsync(
            string query,
            IReadOnlyCollection<string> principals,
            CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult<GraphRagExpansion?>(
                new GraphRagExpansion(SeedId, "OrderPlaced", ["order-service", "billing-service"], false, [Hit]));
        }
    }

    private sealed class FakeEmbeddingService : IBatchEmbeddingService
    {
        private static readonly Dictionary<string, float[]> Vectors = new(StringComparer.Ordinal)
        {
            ["docs"] = new float[1024],
            ["code"] = new float[768],
            ["api_specs"] = new float[768]
        };

        static FakeEmbeddingService()
        {
            Vectors["docs"][0] = 1f;
            Vectors["code"][0] = 2f;
            Vectors["api_specs"][0] = 3f;
        }

        public List<(string Profile, string Text)> Calls { get; } = [];

        public HashSet<string> FailingProfiles { get; } = new(StringComparer.Ordinal);

        public static float[] VectorFor(string profile) => Vectors[profile];

        public Task<EmbeddingBatchResult> EmbedAsync(
            IReadOnlyList<string> texts,
            string profileName,
            CancellationToken cancellationToken = default)
        {
            lock (Calls)
                Calls.Add((profileName, texts[0]));

            if (FailingProfiles.Contains(profileName))
                throw new InvalidOperationException($"Embedding model for '{profileName}' unavailable.");

            return Task.FromResult(new EmbeddingBatchResult([Vectors[profileName]], 1));
        }
    }

    private sealed class FakeReadStore : IHybridSearchReadStore
    {
        private int _active;
        private int _maxObserved;

        public Dictionary<string, IReadOnlyList<RetrievalCandidate>> Results { get; } = new(StringComparer.Ordinal);

        public List<HybridReadStoreRequest> Requests { get; } = [];

        public TimeSpan Delay { get; set; } = TimeSpan.Zero;

        public int MaxObservedConcurrency => _maxObserved;

        public async Task<HybridCandidateBatch> SearchCandidatesAsync(
            HybridReadStoreRequest request,
            CancellationToken cancellationToken = default)
        {
            var active = Interlocked.Increment(ref _active);
            int observed;
            while (active > (observed = _maxObserved) && Interlocked.CompareExchange(ref _maxObserved, active, observed) != observed)
            {
            }

            try
            {
                lock (Requests)
                    Requests.Add(request);

                if (Delay > TimeSpan.Zero)
                    await Task.Delay(Delay, cancellationToken);

                var candidates = Results.TryGetValue(request.IndexProfile, out var found) ? found : [];
                return new HybridCandidateBatch(candidates, [], UsedExactFallback: false);
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }

    private sealed class FakeSettings(int maxConcurrentBranches) : IRetrievalSettingsProvider
    {
        public ProfileRetrievalSettings GetForProfile(string profileName) =>
            new(1.0, 1.0, 60, Harness.ProfileCandidateLimit, 10, "strict_order", 20000, 64);

        public int GetStructuredMaxRows() => 50;

        public RouterBranchSettings GetRouterBranchSettings() =>
            new(maxConcurrentBranches, Harness.PerProfileCandidateLimit);
    }

    private sealed class PassThroughReranker : IReranker
    {
        public Task<RerankOutcome> RerankAsync(
            string query,
            IReadOnlyList<RetrievalCandidate> candidates,
            int topN,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new RerankOutcome(candidates.Take(topN).ToArray(), Reranked: false, TimedOut: false));
    }
}
