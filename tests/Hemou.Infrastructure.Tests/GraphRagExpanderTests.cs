using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class GraphRagExpanderTests
{
    private static readonly string[] Principals = ["role:dev"];
    private const string Commit = "0123456789abcdef0123456789abcdef01234567";

    [Fact]
    public void ExtractSeedTerms_FindsBacktickDottedPascalAndKebabTerms()
    {
        var terms = GraphRagExpander.ExtractSeedTerms("What breaks if `inventory` or order.placed, OrderPlaced and billing-service change?");

        Assert.Equal(["inventory", "order.placed", "OrderPlaced", "billing-service"], terms);
    }

    [Fact]
    public async Task ExpandAsync_ReturnsNull_WhenNoSeedMatches()
    {
        var graph = new FakeGraph();
        var expander = Create(graph);

        Assert.Null(await expander.ExpandAsync("What breaks if OrderPlaced changes?", Principals));
        Assert.Equal(0, graph.ImpactCalls);
    }

    [Fact]
    public async Task ExpandAsync_ReturnsNull_WhenSeedIsAmbiguous()
    {
        var graph = new FakeGraph();
        graph.Search["OrderPlaced"] =
        [
            Node("event:amqp:a/order.placed#OrderPlacedV1", "EventMessage", "OrderPlacedV1"),
            Node("event:amqp:b/order.placed#OrderPlacedV2", "EventMessage", "OrderPlacedV2")
        ];
        var expander = Create(graph);

        Assert.Null(await expander.ExpandAsync("What breaks if OrderPlaced changes?", Principals));
        Assert.Equal(0, graph.ImpactCalls);
    }

    [Fact]
    public async Task ExpandAsync_ReturnsNull_WhenDisabled()
    {
        var graph = new FakeGraph();
        graph.Search["OrderPlaced"] = [Node("event:amqp:x/order.placed#OrderPlaced", "EventMessage", "OrderPlaced")];
        var expander = Create(graph, new GraphRagOptions { Enabled = false });

        Assert.False(expander.Enabled);
        Assert.Null(await expander.ExpandAsync("What breaks if OrderPlaced changes?", Principals));
        Assert.Equal(0, graph.SearchCalls);
    }

    [Fact]
    public async Task ExpandAsync_PrefersExactMatch_AndMapsEdgesToCodeLocatorHits()
    {
        var seed = Node("event:amqp:x/order.placed#OrderPlaced", "EventMessage", "OrderPlaced");
        var graph = new FakeGraph();
        graph.Search["OrderPlaced"] = [Node("event:amqp:x/order.placed#OrderPlacedLegacy", "EventMessage", "OrderPlacedLegacy"), seed];
        var order = new GraphNodeDto(Guid.NewGuid(), "service:local/order-service", "Service", "order-service", "declared", 1, 1);
        var billing = new GraphNodeDto(Guid.NewGuid(), "service:local/billing-service", "Service", "billing-service", "declared", 1, 2);
        var start = new GraphNodeDto(seed.Id, seed.CanonicalKey, seed.Kind, seed.DisplayName, "declared", 1, 0);
        var edges = Enumerable.Range(0, 3)
            .Select(i => new GraphEdgeDto(
                Guid.NewGuid(), order.Id, seed.Id, "Publishes", "amqp", "declared", 0.9,
                new GraphEvidenceLocatorDto("order-service", "contracts/order-placed-events.yaml", Commit, 3 + i, 5 + i)))
            .ToArray();
        graph.Impact = new GraphImpactResultDto(start, "upstream", 2, 2, 4, [start, order, billing], edges, false, null);
        var expander = Create(graph, new GraphRagOptions { MaxExpandedChunks = 2 });

        var expansion = await expander.ExpandAsync("What breaks if OrderPlaced changes?", Principals);

        Assert.NotNull(expansion);
        Assert.Equal(seed.Id, expansion.SeedNodeId);
        Assert.Equal(GraphTraversalDirection.Upstream, graph.LastQuery!.Direction);
        Assert.Equal(2, graph.LastQuery.Depth);
        Assert.Equal(["order-service", "billing-service"], expansion.AffectedServices);
        Assert.Equal(2, expansion.EvidenceHits.Count);
        var hit = expansion.EvidenceHits[0];
        Assert.Equal(GraphImpactSummaryDto.EvidenceSource, hit.Source);
        Assert.Equal("code", hit.IndexProfile);
        Assert.Equal("order-service Publishes OrderPlaced (declared, confidence 0.90)", hit.Content);
        Assert.Equal(new CodeChunkLocatorDto("order-service", "contracts/order-placed-events.yaml", Commit, 3, 5, null), hit.CodeLocator);
    }

    [Fact]
    public async Task ExpandAsync_UsesBothDirections_ForDependsOnPhrasing()
    {
        var seed = Node("service:local/order-service", "Service", "order-service");
        var graph = new FakeGraph();
        graph.Search["order-service"] = [seed];
        var start = new GraphNodeDto(seed.Id, seed.CanonicalKey, seed.Kind, seed.DisplayName, "declared", 1, 0);
        graph.Impact = new GraphImpactResultDto(start, "both", 2, 2, 4, [start], [], false, null);

        var expansion = await Create(graph).ExpandAsync("Who depends on order-service?", Principals);

        Assert.NotNull(expansion);
        Assert.Empty(expansion.AffectedServices);
        Assert.Equal(GraphTraversalDirection.Both, graph.LastQuery!.Direction);
    }

    private static GraphRagExpander Create(FakeGraph graph, GraphRagOptions? options = null) =>
        new(Options.Create(options ?? new GraphRagOptions()), graph);

    private static GraphNodeSummaryDto Node(string key, string kind, string name) =>
        new(Guid.NewGuid(), key, kind, name, "declared", 1);

    private sealed class FakeGraph : IServiceGraphReadService
    {
        public Dictionary<string, IReadOnlyList<GraphNodeSummaryDto>> Search { get; } = new(StringComparer.OrdinalIgnoreCase);
        public GraphImpactResultDto? Impact { get; set; }
        public GraphImpactQuery? LastQuery { get; private set; }
        public int SearchCalls { get; private set; }
        public int ImpactCalls { get; private set; }

        public GraphLimitsDto GetLimits() => new(4, 200, 500);

        public Task<IReadOnlyList<GraphNodeSummaryDto>> SearchNodesAsync(
            string term, IReadOnlyCollection<string> principals, int limit, CancellationToken cancellationToken = default)
        {
            SearchCalls++;
            return Task.FromResult(Search.GetValueOrDefault(term) ?? (IReadOnlyList<GraphNodeSummaryDto>)[]);
        }

        public Task<GraphImpactResultDto?> GetImpactAsync(
            GraphImpactQuery query, IReadOnlyCollection<string> principals, CancellationToken cancellationToken = default)
        {
            ImpactCalls++;
            LastQuery = query;
            return Task.FromResult(Impact);
        }

        public Task<GraphEdgeEvidenceDto?> GetEdgeEvidenceAsync(
            Guid edgeId, IReadOnlyCollection<string> principals, CancellationToken cancellationToken = default) =>
            Task.FromResult<GraphEdgeEvidenceDto?>(null);

        public Task<IReadOnlySet<Guid>> FilterAuthorizedEdgeIdsAsync(
            IReadOnlyCollection<Guid> edgeIds, IReadOnlyCollection<string> principals, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(new HashSet<Guid>());
    }
}
