using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;

namespace Hemou.Domain.Tests;

public sealed class ServiceGraphDomainTests
{
    private static readonly CommitSha Commit = CommitSha.Parse(new string('a', 40));
    private static readonly RepoId Repo = RepoId.From(Guid.Parse("11111111-1111-1111-1111-111111111111"));
    private static readonly CanonicalNodeKey OrderService = CanonicalNodeKey.Service("local", "Order-Service");
    private static readonly CanonicalNodeKey Channel = CanonicalNodeKey.Channel(GraphProtocol.Amqp, "RabbitMQ.Shop.Internal", "order.placed");

    [Fact]
    public void CanonicalKeys_AreNormalizedAndDeterministic()
    {
        Assert.Equal("service:local/order-service", OrderService.Value);
        Assert.Equal(GraphNodeKind.Service, OrderService.Kind);
        Assert.Equal("channel:amqp:rabbitmq.shop.internal/order.placed", Channel.Value);
        Assert.Equal(
            "event:amqp:rabbitmq.shop.internal/order.placed#OrderPlaced",
            CanonicalNodeKey.Event(GraphProtocol.Amqp, "rabbitmq.shop.internal", "order.placed", "OrderPlaced").Value);
        Assert.Equal(
            "endpoint:http:local/order-service:GET /api/v1/orders/{}/lines/{}",
            CanonicalNodeKey.HttpEndpoint(OrderService, "get", "api/v1/orders/${orderId}/lines/42/?x=1").Value);
        Assert.Equal("endpoint:grpc:shop.billing.BillingService/Charge", CanonicalNodeKey.GrpcEndpoint(".shop.billing.BillingService", "Charge").Value);
        Assert.Equal("schema:shop.billing/ChargeRequest@unversioned", CanonicalNodeKey.Schema("shop.billing", "ChargeRequest", null).Value);
        Assert.Equal("datastore:postgres/orders-db", CanonicalNodeKey.DataStore("Postgres", "orders-db").Value);
        Assert.Equal("channel:other:default/order.created", CanonicalNodeKey.Channel(GraphProtocol.Other, null, "order.created").Value);

        var unresolved = CanonicalNodeKey.Unresolved(GraphNodeKind.Endpoint, "GET  /api/v1/orders");
        Assert.True(unresolved.IsUnresolved);
        Assert.Equal(GraphNodeKind.Endpoint, unresolved.Kind);
        Assert.Equal("unresolved:endpoint:GET /api/v1/orders", unresolved.Value);
        Assert.Equal(unresolved, CanonicalNodeKey.Parse(" unresolved:endpoint:GET /api/v1/orders "));
    }

    [Fact]
    public void ChannelScope_LowercasesOnlyTheHost_AndKeepsVhostCase()
    {
        var upper = CanonicalNodeKey.Channel(GraphProtocol.Amqp, "Broker.Local:5672%2FProd", "order.placed");
        var lower = CanonicalNodeKey.Channel(GraphProtocol.Amqp, "broker.local:5672%2Fprod", "order.placed");

        Assert.Equal("channel:amqp:broker.local:5672%2FProd/order.placed", upper.Value);
        Assert.NotEqual(upper, lower);
        Assert.Equal(
            "event:amqp:broker.local:5672%2FProd/order.placed#OrderPlaced",
            CanonicalNodeKey.Event(GraphProtocol.Amqp, "BROKER.local:5672%2FProd", "order.placed", "OrderPlaced").Value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("service")]
    [InlineData("service:")]
    [InlineData("widget:foo")]
    [InlineData("service:local/a\nb")]
    public void CanonicalKey_RejectsInvalidValues(string value)
    {
        Assert.Throws<ArgumentException>(() => CanonicalNodeKey.Parse(value));
    }

    [Fact]
    public void CanonicalKey_RejectsOverlongValues_AndTruncatesUnresolvedRaw()
    {
        Assert.Throws<ArgumentException>(() => CanonicalNodeKey.Parse("service:" + new string('a', CanonicalNodeKey.MaxLength)));
        Assert.Equal(CanonicalNodeKey.MaxLength, CanonicalNodeKey.Unresolved(GraphNodeKind.Service, new string('x', 1000)).Value.Length);
        Assert.Throws<ArgumentException>(() => CanonicalNodeKey.HttpEndpoint(CanonicalNodeKey.Unresolved(GraphNodeKind.Service, "x"), "GET", "/"));
    }

    [Fact]
    public void Confidence_MustBeWithinZeroAndOne()
    {
        Assert.ThrowsAny<ArgumentException>(() => new NodeAssertion(OrderService, "order-service", GraphProvenance.Declared, 1.5));
        Assert.ThrowsAny<ArgumentException>(() => Edge(OrderService, Channel, -0.1));
    }

    [Fact]
    public void Slice_DedupesAssertionsByProvenanceThenConfidence()
    {
        var slice = RepositoryGraphSlice.Create(
            Repo,
            Commit,
            [
                new NodeAssertion(OrderService, "inferred-high", GraphProvenance.Inferred, 0.99),
                new NodeAssertion(OrderService, "declared-low", GraphProvenance.Declared, 0.5),
                new NodeAssertion(OrderService, "declared-high", GraphProvenance.Declared, 0.9),
                new NodeAssertion(OrderService, "unresolved", GraphProvenance.Unresolved, 1.0)
            ],
            []);

        var assertion = Assert.Single(slice.Assertions);
        Assert.Equal("declared-high", assertion.DisplayName);
    }

    [Fact]
    public void Slice_DropsSelfLoops_DedupesEdges_AndAddsEndpointAssertions()
    {
        var unresolved = CanonicalNodeKey.Unresolved(GraphNodeKind.Endpoint, "GET /api/x");
        var slice = RepositoryGraphSlice.Create(
            Repo,
            Commit,
            [new NodeAssertion(OrderService, "order-service", GraphProvenance.Declared, 1.0)],
            [
                Edge(OrderService, OrderService, 1.0),
                Edge(OrderService, Channel, 0.6),
                Edge(OrderService, Channel, 0.9),
                new GraphEdge(OrderService, unresolved, GraphEdgeKind.Calls, GraphProtocol.Http, Evidence(), GraphProvenance.Unresolved, 0.3)
            ]);

        Assert.Equal(2, slice.Edges.Count);
        Assert.Equal(0.9, slice.Edges.Single(e => e.To == Channel).Confidence);
        Assert.DoesNotContain(slice.Edges, e => e.IsSelfLoop);

        Assert.Equal(3, slice.Assertions.Count);
        Assert.Equal(GraphProvenance.Declared, slice.Assertions.Single(a => a.Key == OrderService).Provenance);
        var channelAssertion = slice.Assertions.Single(a => a.Key == Channel);
        Assert.Equal(GraphProvenance.Inferred, channelAssertion.Provenance);
        Assert.Equal(GraphNodeKind.Channel, channelAssertion.Kind);
        Assert.Equal("order.placed", channelAssertion.DisplayName);
        Assert.Equal(GraphProvenance.Unresolved, slice.Assertions.Single(a => a.Key == unresolved).Provenance);
        Assert.All(slice.Edges, e =>
        {
            Assert.Contains(slice.Assertions, a => a.Key == e.From);
            Assert.Contains(slice.Assertions, a => a.Key == e.To);
        });
    }

    [Fact]
    public void LimitEdges_KeepsDeclaredAndHigherConfidenceEdges()
    {
        var schema = CanonicalNodeKey.Schema("order.placed", "OrderPlacedPayload", "1.0.0");
        var store = CanonicalNodeKey.DataStore("postgres", "orders-db");
        var slice = RepositoryGraphSlice.Create(
            Repo,
            Commit,
            [],
            [
                new GraphEdge(OrderService, Channel, GraphEdgeKind.Publishes, GraphProtocol.Amqp, Evidence(), GraphProvenance.Declared, 1.0),
                new GraphEdge(OrderService, store, GraphEdgeKind.ReadsWrites, GraphProtocol.Sql, Evidence(), GraphProvenance.Inferred, 0.7),
                new GraphEdge(Channel, schema, GraphEdgeKind.UsesPayloadSchema, GraphProtocol.Amqp, Evidence(), GraphProvenance.Inferred, 0.9)
            ]);

        Assert.Same(slice, slice.LimitEdges(3));
        var limited = slice.LimitEdges(2);

        Assert.True(limited.IsTruncated);
        Assert.Equal(2, limited.Edges.Count);
        Assert.DoesNotContain(limited.Edges, e => e.To == store);
        Assert.Equal(slice.Assertions.Count, limited.Assertions.Count);
    }

    private static GraphEdge Edge(CanonicalNodeKey from, CanonicalNodeKey to, double confidence) =>
        new(from, to, GraphEdgeKind.Publishes, GraphProtocol.Amqp, Evidence(), GraphProvenance.Declared, confidence);

    private static EvidenceLocator Evidence() =>
        new(RelativePath.Parse("contracts/events.yaml"), Commit, new LineRange(1, 1));
}
