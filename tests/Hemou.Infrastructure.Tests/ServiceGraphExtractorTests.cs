using System.Text;
using Hemou.Application.SoftwareKnowledge.Graph;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.SoftwareKnowledge.Graph;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Tests;

public sealed class ServiceGraphExtractorTests
{
    private static readonly CommitSha Commit = CommitSha.Parse(new string('b', 40));
    private static readonly IOptions<ApiContractParsingOptions> ParsingOptions = Options.Create(new ApiContractParsingOptions());
    private static readonly ServiceIdentityResolver Resolver = new(Options.Create(new ServiceGraphOptions
    {
        ServiceAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["orders"] = "order-service" }
    }));

    [Fact]
    public async Task AsyncApi_SampleRepos_PublishAndConsumeTheSameCanonicalChannel()
    {
        var extractor = new AsyncApiGraphExtractor(Resolver, ParsingOptions, NullLogger<AsyncApiGraphExtractor>.Instance);
        var order = await extractor.ExtractAsync(SampleContext("order-service", "contracts/order-placed-events.yaml", "contracts/order-events.yaml"), CancellationToken.None);
        var billing = await extractor.ExtractAsync(SampleContext("billing-service", "contracts/billing-subscriptions.yaml"), CancellationToken.None);
        var notification = await extractor.ExtractAsync(SampleContext("notification-worker", "contracts/notification-subscriptions.yaml"), CancellationToken.None);

        const string channel = "channel:amqp:rabbitmq.shop.internal/order.placed";
        const string message = "event:amqp:rabbitmq.shop.internal/order.placed#OrderPlaced";
        var publish = Assert.Single(order.Edges, e => e.To.Value == channel);
        Assert.Equal("service:local/order-service", publish.From.Value);
        Assert.Equal(GraphEdgeKind.Publishes, publish.Kind);
        Assert.Equal(GraphProtocol.Amqp, publish.Protocol);
        Assert.Equal(GraphProvenance.Declared, publish.Provenance);
        Assert.Equal(1.0, publish.Confidence);
        Assert.Equal("contracts/order-placed-events.yaml", publish.Evidence.Path.Value);
        Assert.True(publish.Evidence.Lines.StartLine > 1);

        Assert.Contains(order.Edges, e => e.From.Value == channel && e.To.Value == message && e.Kind == GraphEdgeKind.UsesPayloadSchema);
        Assert.Contains(order.Edges, e => e.From.Value == message && e.To.Value == "schema:order.placed/OrderPlacedPayload@1.0.0");
        Assert.Contains(order.Edges, e => e.To.Value == "channel:other:default/order.created" && e.Kind == GraphEdgeKind.Publishes);
        Assert.Contains(order.Edges, e => e.To.Value == "channel:other:default/order.created" && e.Kind == GraphEdgeKind.Consumes);

        foreach (var (result, service) in new[] { (billing, "service:local/billing-service"), (notification, "service:local/notification-worker") })
        {
            var consume = Assert.Single(result.Edges, e => e.To.Value == channel);
            Assert.Equal(service, consume.From.Value);
            Assert.Equal(GraphEdgeKind.Consumes, consume.Kind);
            Assert.Contains(result.Edges, e => e.To.Value == message);
        }
    }

    [Fact]
    public async Task AsyncApi2_SubscribeMeansPublish_AndXServiceOverridesOwner()
    {
        const string spec = """
            asyncapi: 2.6.0
            info:
              title: Legacy
              version: 2.0.0
              x-service: Orders
            servers:
              prod:
                url: Kafka.Shop.Internal:9092
                protocol: kafka
            channels:
              order.shipped:
                subscribe:
                  message:
                    name: OrderShipped
                    payload:
                      $ref: '#/components/schemas/Shipped'
                publish:
                  message:
                    name: ShipRequested
                    payload:
                      type: object
            components:
              schemas:
                Shipped:
                  type: object
            """;
        var extractor = new AsyncApiGraphExtractor(Resolver, ParsingOptions, NullLogger<AsyncApiGraphExtractor>.Instance);

        var result = await extractor.ExtractAsync(Context("legacy-repo", File("events.yaml", spec)), CancellationToken.None);

        var publish = Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.Publishes);
        Assert.Equal("service:local/order-service", publish.From.Value);
        Assert.Equal(GraphProtocol.Kafka, publish.Protocol);
        Assert.StartsWith("channel:kafka:kafka.shop.internal", publish.To.Value, StringComparison.Ordinal);
        Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.Consumes);
        Assert.Contains(result.Edges, e => e.To.Value.EndsWith("#OrderShipped", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AsyncApi_BrokersOnSameHostWithDifferentPortOrPathname_HaveDistinctCanonicalKeys()
    {
        static string Spec(string host, string? pathname) => $"""
            asyncapi: 3.0.0
            info:
              title: Orders
              version: 1.0.0
            servers:
              broker:
                host: {host}
                protocol: amqp
            {(pathname is null ? string.Empty : $"    pathname: {pathname}")}
            channels:
              orderPlaced:
                address: order.placed
                messages:
                  OrderPlaced:
                    name: OrderPlaced
                    payload:
                      type: object
            operations:
              publishOrderPlaced:
                action: send
                channel:
                  $ref: '#/channels/orderPlaced'
            """;
        var extractor = new AsyncApiGraphExtractor(Resolver, ParsingOptions, NullLogger<AsyncApiGraphExtractor>.Instance);
        var variants = new[]
        {
            Spec("RabbitMQ.Shop.Internal:5672", "/prod"),
            Spec("rabbitmq.shop.internal:5673", "/prod"),
            Spec("rabbitmq.shop.internal:5672", "/staging"),
            Spec("rabbitmq.shop.internal", null)
        };

        var channels = new List<string>();
        var events = new List<string>();
        foreach (var spec in variants)
        {
            var result = await extractor.ExtractAsync(Context("order-service", File("events.yaml", spec)), CancellationToken.None);
            channels.Add(Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.Publishes).To.Value);
            events.Add(Assert.Single(result.Assertions, a => a.Key.Kind == GraphNodeKind.EventMessage).Key.Value);
        }

        Assert.Equal("channel:amqp:rabbitmq.shop.internal:5672%2Fprod/order.placed", channels[0]);
        Assert.Equal("event:amqp:rabbitmq.shop.internal:5672%2Fprod/order.placed#OrderPlaced", events[0]);
        Assert.Equal("channel:amqp:rabbitmq.shop.internal/order.placed", channels[3]);
        Assert.Equal(variants.Length, channels.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(variants.Length, events.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task AsyncApi2_BrokerUrlUserInfoIsDiscarded_AndVhostCaseIsPreserved()
    {
        static string Spec(string url) => $"""
            asyncapi: 2.6.0
            info:
              title: Orders
              version: 1.0.0
            servers:
              prod:
                url: {url}
                protocol: amqp
            channels:
              order.placed:
                subscribe:
                  message:
                    name: OrderPlaced
                    payload:
                      type: object
            """;
        var extractor = new AsyncApiGraphExtractor(Resolver, ParsingOptions, NullLogger<AsyncApiGraphExtractor>.Instance);

        var upper = await extractor.ExtractAsync(Context("order-service", File("events.yaml", Spec("amqp://alice:secret@Broker.Local:5672/Prod"))), CancellationToken.None);
        var lower = await extractor.ExtractAsync(Context("order-service", File("events.yaml", Spec("amqp://Broker.Local:5672/prod"))), CancellationToken.None);

        var upperChannel = Assert.Single(upper.Edges, e => e.Kind == GraphEdgeKind.Publishes).To.Value;
        var lowerChannel = Assert.Single(lower.Edges, e => e.Kind == GraphEdgeKind.Publishes).To.Value;
        Assert.Equal("channel:amqp:broker.local:5672%2FProd/order.placed", upperChannel);
        Assert.Equal("channel:amqp:broker.local:5672%2Fprod/order.placed", lowerChannel);
        Assert.All(
            upper.Assertions.Select(a => a.Key.Value).Concat(upper.Edges.SelectMany(e => new[] { e.From.Value, e.To.Value })),
            key =>
            {
                Assert.DoesNotContain("alice", key, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("secret", key, StringComparison.OrdinalIgnoreCase);
            });
    }

    [Fact]
    public async Task OpenApi_SampleOrderApi_ContributesDeclaredEndpoints()
    {
        var extractor = new OpenApiAndHttpGraphExtractor(Resolver, ParsingOptions, NullLogger<OpenApiAndHttpGraphExtractor>.Instance);

        var result = await extractor.ExtractAsync(SampleContext("order-service", "contracts/order-api.yaml"), CancellationToken.None);

        Assert.Contains(result.Edges, e => e.From.Value == "service:local/order-service" &&
                                           e.To.Value == "endpoint:http:local/order-service:POST /api/v1/orders" &&
                                           e.Provenance == GraphProvenance.Declared);
    }

    [Fact]
    public async Task OpenApi_OwnsEndpoints_AndHttpClientsCallNormalizedEndpoints()
    {
        const string openApi = """
            openapi: 3.0.3
            info:
              title: Orders
              version: 1.0.0
            paths:
              /api/v1/orders/{id}:
                get:
                  operationId: getOrder
                  responses:
                    '200':
                      description: ok
                      content:
                        application/json:
                          schema:
                            $ref: '#/components/schemas/Order'
            components:
              schemas:
                Order:
                  type: object
            """;
        var extractor = new OpenApiAndHttpGraphExtractor(Resolver, ParsingOptions, NullLogger<OpenApiAndHttpGraphExtractor>.Instance);

        var owner = await extractor.ExtractAsync(Context("order-service", File("contracts/orders.yaml", openApi)), CancellationToken.None);
        var owns = Assert.Single(owner.Edges, e => e.Kind == GraphEdgeKind.OwnsEndpoint);
        Assert.Equal("endpoint:http:local/order-service:GET /api/v1/orders/{}", owns.To.Value);
        Assert.Contains(owner.Edges, e => e.From == owns.To && e.To.Value == "schema:order-service/Order@1.0.0");

        var billing = await extractor.ExtractAsync(SampleContext("billing-service", "src/orderLookup.ts"), CancellationToken.None);
        var call = Assert.Single(billing.Edges);
        Assert.Equal(owns.To, call.To);
        Assert.Equal(GraphEdgeKind.Calls, call.Kind);
        Assert.Equal(GraphProvenance.Inferred, call.Provenance);
        Assert.Equal(OpenApiAndHttpGraphExtractor.ResolvedClientConfidence, call.Confidence);
        Assert.Equal(9, call.Evidence.Lines.StartLine);

        var inventory = await extractor.ExtractAsync(SampleContext("order-service", "src/Orders/InventoryClient.cs"), CancellationToken.None);
        Assert.Equal("endpoint:http:local/inventory-service:GET /api/v1/inventory/{}", Assert.Single(inventory.Edges).To.Value);
    }

    [Fact]
    public async Task HttpClients_RelativeUrlsAreUnresolved_AndNonUrlsAreIgnored()
    {
        const string python = """
            import requests
            requests.post("/api/v1/charges/42", json={})
            requests.get("not a url")
            requests.delete(f"http://orders:8080/api/v1/orders/{order_id}")
            """;
        var extractor = new OpenApiAndHttpGraphExtractor(Resolver, ParsingOptions, NullLogger<OpenApiAndHttpGraphExtractor>.Instance);

        var result = await extractor.ExtractAsync(Context("worker", File("app/client.py", python)), CancellationToken.None);

        Assert.Equal(2, result.Edges.Count);
        var unresolved = Assert.Single(result.Edges, e => e.To.IsUnresolved);
        Assert.Equal(GraphProvenance.Unresolved, unresolved.Provenance);
        Assert.Equal(OpenApiAndHttpGraphExtractor.UnresolvedClientConfidence, unresolved.Confidence);
        Assert.Contains(result.Edges, e => e.To.Value == "endpoint:http:local/order-service:DELETE /api/v1/orders/{}");
    }

    [Fact]
    public async Task Grpc_OwnsRpcEndpoints_LiteralClientsCall_AndVendoredProtosAreSkipped()
    {
        var extractor = new GrpcGraphExtractor(NullLogger<GrpcGraphExtractor>.Instance);
        var billing = await extractor.ExtractAsync(SampleContext("billing-service", "proto/billing.proto"), CancellationToken.None);

        const string charge = "endpoint:grpc:shop.billing.BillingService/Charge";
        var owns = Assert.Single(billing.Edges, e => e.Kind == GraphEdgeKind.OwnsEndpoint);
        Assert.Equal("service:local/billing-service", owns.From.Value);
        Assert.Equal(charge, owns.To.Value);
        Assert.Equal(GraphProtocol.Grpc, owns.Protocol);
        Assert.Contains(billing.Edges, e => e.From.Value == charge && e.To.Value == "schema:shop.billing/ChargeRequest@unversioned");
        Assert.Contains(billing.Edges, e => e.From.Value == charge && e.To.Value == "schema:shop.billing/ChargeResponse@unversioned");

        var order = await extractor.ExtractAsync(SampleContext("order-service", "src/Billing/BillingGateway.cs"), CancellationToken.None);
        var call = Assert.Single(order.Edges);
        Assert.Equal(charge, call.To.Value);
        Assert.Equal(GrpcGraphExtractor.LiteralClientConfidence, call.Confidence);

        const string proto = "syntax = \"proto3\";\npackage ext.lib;\nservice Lib { rpc Do(A) returns (B); }\n";
        var vendored = await extractor.ExtractAsync(Context("x", File("third_party/lib/lib.proto", proto), File("vendor/lib.proto", proto)), CancellationToken.None);
        Assert.Empty(vendored.Edges);
    }

    [Fact]
    public async Task Grpc_GeneratedClientsResolveAgainstProtosInSlice()
    {
        const string proto = "syntax = \"proto3\";\npackage shop.stock;\n// service Ignored { rpc No(A) returns (B); }\nservice StockService {\n  rpc Reserve(ReserveRequest) returns (ReserveReply);\n}\n";
        const string client = "var client = new StockService.StockServiceClient(channel);\nawait client.ReserveAsync(request);\nvar other = new Unknown.UnknownClient(channel);\n";
        var extractor = new GrpcGraphExtractor(NullLogger<GrpcGraphExtractor>.Instance);

        var result = await extractor.ExtractAsync(Context("order-service", File("protos/stock.proto", proto), File("src/Stock.cs", client)), CancellationToken.None);

        Assert.DoesNotContain(result.Edges, e => e.To.Value.Contains("Ignored", StringComparison.Ordinal));
        var call = Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.Calls && !e.To.IsUnresolved);
        Assert.Equal("endpoint:grpc:shop.stock.StockService/Reserve", call.To.Value);
        Assert.Equal(GrpcGraphExtractor.GeneratedClientConfidence, call.Confidence);
        Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.Calls && e.To.IsUnresolved);
    }

    [Fact]
    public async Task Compose_DependsOnServicesAndDatastores()
    {
        var extractor = new ManifestAndDbGraphExtractor(Resolver, ParsingOptions, NullLogger<ManifestAndDbGraphExtractor>.Instance);

        var result = await extractor.ExtractAsync(SampleContext("order-service", "docker-compose.yml"), CancellationToken.None);

        var calls = Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.Calls);
        Assert.Equal("service:local/order-service", calls.From.Value);
        Assert.Equal("service:local/billing-service", calls.To.Value);
        Assert.Equal(GraphProtocol.Other, calls.Protocol);
        Assert.Equal(GraphProvenance.Inferred, calls.Provenance);

        var store = Assert.Single(result.Edges, e => e.Kind == GraphEdgeKind.ReadsWrites);
        Assert.Equal("service:local/order-service", store.From.Value);
        Assert.Equal("datastore:postgres/orders-db", store.To.Value);
        Assert.Equal(GraphProtocol.Sql, store.Protocol);
        Assert.Contains(result.Assertions, a => a.Key == store.To && a.Kind == GraphNodeKind.DataStore);
    }

    [Fact]
    public async Task AppSettings_ConnectionStringsReadWritePostgres()
    {
        const string settings = """{ "ConnectionStrings": { "Orders": "Host=db;Port=5432;Database=orders;Username=app" } }""";
        var extractor = new ManifestAndDbGraphExtractor(Resolver, ParsingOptions, NullLogger<ManifestAndDbGraphExtractor>.Instance);

        var result = await extractor.ExtractAsync(Context("order-service", File("src/appsettings.Production.json", settings)), CancellationToken.None);

        var edge = Assert.Single(result.Edges);
        Assert.Equal("datastore:postgres/orders", edge.To.Value);
        Assert.Equal(GraphEdgeKind.ReadsWrites, edge.Kind);
    }

    [Fact]
    public async Task Extractors_DoNotThrowOnGarbageInput()
    {
        var garbage = new[]
        {
            File("contracts/bad.yaml", "asyncapi: 3.0.0\nchannels: [\n  : : {{{"),
            File("contracts/openapi.json", "{\"openapi\":\"3.1.0\",\"paths\":{\"/x\":{\"get\":7}}"),
            File("docker-compose.yml", "services:\n  - just\n  - a list\n"),
            File("compose.yaml", "\u0000\u0001binary"),
            File("api.proto", "service { rpc ( returns ;"),
            File("src/a.cs", "client.GetAsync(\"http://\"); client.PostAsync(\"https://:/??\");"),
            File("src/b.ts", "fetch(`${base}`); axios.get('');"),
            File("appsettings.json", "Host=;Database=")
        };
        var extractors = new IServiceGraphExtractor[]
        {
            new AsyncApiGraphExtractor(Resolver, ParsingOptions, NullLogger<AsyncApiGraphExtractor>.Instance),
            new OpenApiAndHttpGraphExtractor(Resolver, ParsingOptions, NullLogger<OpenApiAndHttpGraphExtractor>.Instance),
            new GrpcGraphExtractor(NullLogger<GrpcGraphExtractor>.Instance),
            new ManifestAndDbGraphExtractor(Resolver, ParsingOptions, NullLogger<ManifestAndDbGraphExtractor>.Instance)
        };

        foreach (var extractor in extractors)
        {
            var result = await extractor.ExtractAsync(Context("garbage", garbage), CancellationToken.None);
            RepositoryGraphSlice.Create(RepoId.New(), Commit, result.Assertions, result.Edges);
        }
    }

    [Fact]
    public void IdentityResolver_AppliesAliasesAndRejectsUnresolvableHosts()
    {
        Assert.Equal("service:local/order-service", Resolver.ResolveService("Orders").Value);
        Assert.Equal("service:local/order-service", Resolver.ResolveHost("orders.shop.svc.cluster.local")!.Value);
        Assert.Equal("service:local/inventory-service", Resolver.ResolveHost("Inventory-Service")!.Value);
        Assert.Null(Resolver.ResolveHost("localhost"));
        Assert.Null(Resolver.ResolveHost("10.0.0.5"));
        Assert.Null(Resolver.ResolveHost("{baseHost}"));
    }

    private static GraphExtractionContext Context(string repositoryName, params GraphSourceFile[] files) =>
        new(RepoId.New(), repositoryName, Commit, files, Resolver.ResolveService(repositoryName));

    private static GraphExtractionContext SampleContext(string repositoryName, params string[] relativePaths) =>
        Context(
            repositoryName,
            relativePaths
                .Select(p => File(p, System.IO.File.ReadAllText(Path.Combine(SamplesRoot(), repositoryName, p.Replace('/', Path.DirectorySeparatorChar)))))
                .ToArray());

    private static GraphSourceFile File(string path, string content) =>
        new(RelativePath.Parse(path), Commit, new string('c', 64), Encoding.UTF8.GetBytes(content.Replace("\r\n", "\n", StringComparison.Ordinal)));

    private static string SamplesRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "samples", "repos");
            if (Directory.Exists(candidate))
                return candidate;
        }

        throw new DirectoryNotFoundException("samples/repos not found above the test output directory.");
    }
}
