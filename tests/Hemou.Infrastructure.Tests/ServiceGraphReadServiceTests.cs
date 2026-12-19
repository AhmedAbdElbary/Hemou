using System.Text.Json;
using Dapper;
using Hemou.Application;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Hemou.Infrastructure.SoftwareKnowledge.Graph;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class ServiceGraphReadServiceTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string Dev = "role:dev";
    private const string Secret = "role:secret";
    private static readonly string Commit = new('a', 40);
    private static readonly string[] DevPrincipals = [Dev, "user:dev-1"];

    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m10_graphread_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;
        var root = Path.Combine(Path.GetTempPath(), $"hemou_m10_graphread_{Guid.NewGuid():N}");
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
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
                ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(root, "ws"),
                ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(root, "snaps")
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouAuditAndOutbox(config);
        services.AddHemouRetrieval(config);
        services.AddHemouSoftwareKnowledge(config);
        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using var adminConn = new NpgsqlConnection(postgres.ConnectionString);
        await adminConn.OpenAsync();
        await adminConn.ExecuteAsync(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
            new { dbName = _dbName });
        await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
    }

    [Fact]
    public async Task HiddenIntermediateNode_InHiddenRepository_DoesNotLeakNodeOrAnythingBehindIt()
    {
        var visible = await RepoAsync("visible-repo", Dev);
        var hidden = await RepoAsync("hidden-repo", Secret);
        var a = await NodeAsync("service:local/a-service", "Service", (visible, "a-service", Dev));
        var h = await NodeAsync("service:local/hidden-broker", "Service", (hidden, "hidden-broker", Secret));
        var c = await NodeAsync("service:local/c-service", "Service", (visible, "c-service", Dev), (hidden, "TopSecretName", Secret));
        var ah = await EdgeAsync(a, h, "Calls", hidden, Secret);
        var hc = await EdgeAsync(h, c, "Calls", hidden, Secret);
        var service = CreateService();

        foreach (var (start, direction) in new[]
                 {
                     (a, GraphTraversalDirection.Downstream), (a, GraphTraversalDirection.Upstream), (a, GraphTraversalDirection.Both),
                     (c, GraphTraversalDirection.Downstream), (c, GraphTraversalDirection.Upstream), (c, GraphTraversalDirection.Both)
                 })
        {
            var result = await service.GetImpactAsync(new GraphImpactQuery(start, direction, 4), DevPrincipals);

            Assert.NotNull(result);
            Assert.Equal(start, Assert.Single(result.Nodes).Id);
            Assert.Empty(result.Edges);
            Assert.False(result.Truncated);
            AssertNoLeak(result, h, "hidden-broker", "TopSecretName", "hidden-repo");
        }

        var cNode = (await service.GetImpactAsync(new GraphImpactQuery(c, GraphTraversalDirection.Both, 1), DevPrincipals))!.Start;
        Assert.Equal("c-service", cNode.DisplayName);

        Assert.Null(await service.GetImpactAsync(new GraphImpactQuery(h, GraphTraversalDirection.Both, 4), DevPrincipals));
        Assert.Empty(await service.SearchNodesAsync("hidden-broker", DevPrincipals, 10));
        Assert.Empty(await service.SearchNodesAsync("TopSecret", DevPrincipals, 10));
        Assert.Null(await service.GetEdgeEvidenceAsync(ah, DevPrincipals));
        Assert.Null(await service.GetEdgeEvidenceAsync(hc, DevPrincipals));

        // The secret principal does see the full chain, proving the hiding is ACL-driven.
        var secretView = await service.GetImpactAsync(new GraphImpactQuery(h, GraphTraversalDirection.Both, 4), [Secret]);
        Assert.NotNull(secretView);
        Assert.Contains(secretView.Nodes, n => n.Id == c);
    }

    [Fact]
    public async Task HiddenIntermediateNode_WithAuthorizedEdgesButOnlyUnauthorizedAssertion_IsNotTraversed()
    {
        var visible = await RepoAsync("visible-repo", Dev);
        var hidden = await RepoAsync("hidden-repo", Secret);
        var a = await NodeAsync("service:local/a-service", "Service", (visible, "a-service", Dev));
        var h = await NodeAsync("channel:amqp:broker/secret.topic", "Channel", (hidden, "secret.topic", Secret));
        var c = await NodeAsync("service:local/c-service", "Service", (visible, "c-service", Dev));
        var ah = await EdgeAsync(a, h, "Publishes", visible, Dev);
        await EdgeAsync(c, h, "Consumes", visible, Dev);
        var service = CreateService();

        var downstream = await service.GetImpactAsync(new GraphImpactQuery(a, GraphTraversalDirection.Downstream, 4), DevPrincipals);
        var both = await service.GetImpactAsync(new GraphImpactQuery(c, GraphTraversalDirection.Both, 4), DevPrincipals);

        foreach (var result in new[] { downstream!, both! })
        {
            Assert.Single(result.Nodes);
            Assert.Empty(result.Edges);
            AssertNoLeak(result, h, "secret.topic", "secret.topic", "hidden-repo");
        }

        Assert.Empty(await service.SearchNodesAsync("secret.topic", DevPrincipals, 10));
        Assert.Null(await service.GetEdgeEvidenceAsync(ah, DevPrincipals));
    }

    [Fact]
    public async Task RevokedLiveRepositoryAcl_HidesNodesAndEdgesDespiteStaleDenormalizedPrincipals()
    {
        var visible = await RepoAsync("visible-repo", Dev);
        var revoked = await RepoAsync("revoked-repo", Dev);
        var a = await NodeAsync("service:local/a-service", "Service", (visible, "a-service", Dev));
        var b = await NodeAsync("service:local/b-service", "Service", (revoked, "b-service", Dev));
        var c = await NodeAsync("service:local/c-service", "Service", (revoked, "c-service", Dev));
        var ab = await EdgeAsync(a, b, "Calls", revoked, Dev);
        await EdgeAsync(b, c, "Calls", revoked, Dev);
        var service = CreateService();

        var before = await service.GetImpactAsync(new GraphImpactQuery(a, GraphTraversalDirection.Downstream, 4), DevPrincipals);
        Assert.Equal([a, b, c], before!.Nodes.Select(n => n.Id).ToArray());
        Assert.NotNull(await service.GetEdgeEvidenceAsync(ab, DevPrincipals));

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.ExecuteAsync(
                "UPDATE software_knowledge.code_repositories SET allowed_principals = ARRAY['role:other'] WHERE id = @revoked;",
                new { revoked });
        }

        var after = await service.GetImpactAsync(new GraphImpactQuery(a, GraphTraversalDirection.Downstream, 4), DevPrincipals);
        Assert.Equal(a, Assert.Single(after!.Nodes).Id);
        Assert.Empty(after.Edges);
        AssertNoLeak(after, b, "b-service", "c-service", "revoked-repo");
        Assert.Null(await service.GetImpactAsync(new GraphImpactQuery(b, GraphTraversalDirection.Both, 4), DevPrincipals));
        Assert.Empty(await service.SearchNodesAsync("b-service", DevPrincipals, 10));
        Assert.Null(await service.GetEdgeEvidenceAsync(ab, DevPrincipals));
    }

    [Fact]
    public async Task HighFanOut_IsTruncatedByEdgesOrNodesWithinCaps()
    {
        var repo = await RepoAsync("fanout-repo", Dev);
        var seed = await NodeAsync("channel:amqp:broker/busy.topic", "Channel", (repo, "busy.topic", Dev));
        for (var i = 0; i < 12; i++)
        {
            var consumer = await NodeAsync($"service:local/consumer-{i:D2}", "Service", (repo, $"consumer-{i:D2}", Dev));
            await EdgeAsync(consumer, seed, "Consumes", repo, Dev);
        }

        var byEdges = await CreateService(new ServiceGraphOptions { MaxExpandedEdges = 5, MaxExpandedNodes = 50 })
            .GetImpactAsync(new GraphImpactQuery(seed, GraphTraversalDirection.Upstream, 2), DevPrincipals);
        Assert.True(byEdges!.Truncated);
        Assert.Equal("edges", byEdges.TruncationReason);
        Assert.Equal(5, byEdges.Edges.Count);
        Assert.Equal(6, byEdges.Nodes.Count);

        var byNodes = await CreateService(new ServiceGraphOptions { MaxExpandedEdges = 50, MaxExpandedNodes = 4 })
            .GetImpactAsync(new GraphImpactQuery(seed, GraphTraversalDirection.Upstream, 2), DevPrincipals);
        Assert.True(byNodes!.Truncated);
        Assert.Equal("nodes", byNodes.TruncationReason);
        Assert.Equal(4, byNodes.Nodes.Count);
        Assert.Equal(seed, byNodes.Nodes[0].Id);
        Assert.Equal(3, byNodes.Edges.Count);
        Assert.All(byNodes.Edges, e => Assert.Contains(byNodes.Nodes, n => n.Id == e.FromNodeId));
    }

    [Fact]
    public async Task Cycle_TerminatesWithoutDuplicates()
    {
        var repo = await RepoAsync("cycle-repo", Dev);
        var a = await NodeAsync("service:local/a-service", "Service", (repo, "a-service", Dev));
        var b = await NodeAsync("service:local/b-service", "Service", (repo, "b-service", Dev));
        await EdgeAsync(a, b, "Calls", repo, Dev);
        await EdgeAsync(b, a, "Calls", repo, Dev);

        var result = await CreateService().GetImpactAsync(new GraphImpactQuery(a, GraphTraversalDirection.Both, 4), DevPrincipals);

        Assert.Equal(2, result!.Nodes.Count);
        Assert.Equal(2, result.Edges.Count);
        Assert.Equal(result.Edges.Count, result.Edges.Select(e => e.Id).Distinct().Count());
        Assert.Equal(0, result.Nodes.Single(n => n.Id == a).Hop);
        Assert.Equal(1, result.Nodes.Single(n => n.Id == b).Hop);
        Assert.False(result.Truncated);
    }

    [Fact]
    public async Task Depth_IsClampedToServerMaximum_AndFrontierMarksDepthTruncation()
    {
        var repo = await RepoAsync("chain-repo", Dev);
        var chain = new List<Guid>();
        for (var i = 0; i <= 6; i++)
            chain.Add(await NodeAsync($"service:local/chain-{i}", "Service", (repo, $"chain-{i}", Dev)));
        for (var i = 0; i < 6; i++)
            await EdgeAsync(chain[i], chain[i + 1], "Calls", repo, Dev);

        var result = await CreateService().GetImpactAsync(new GraphImpactQuery(chain[0], GraphTraversalDirection.Downstream, 99), DevPrincipals);

        Assert.Equal(99, result!.RequestedDepth);
        Assert.Equal(4, result.AppliedDepth);
        Assert.Equal(4, result.MaxDepth);
        Assert.Equal(4, result.Nodes.Max(n => n.Hop));
        Assert.Equal(5, result.Nodes.Count);
        Assert.True(result.Truncated);
        Assert.Equal("depth", result.TruncationReason);
        Assert.Equal("downstream", result.Direction);
    }

    [Fact]
    public async Task SchemaStart_UpstreamReachesEventChannelAndServices_AndMissingSnapshotIsStale()
    {
        var repo = await RepoAsync("order-service", Dev);
        var publisher = await NodeAsync("service:local/order-service", "Service", (repo, "order-service", Dev));
        var consumer = await NodeAsync("service:local/billing-service", "Service", (repo, "billing-service", Dev));
        var channel = await NodeAsync("channel:amqp:rabbitmq.shop.internal/order.placed", "Channel", (repo, "order.placed", Dev));
        var evt = await NodeAsync("event:amqp:rabbitmq.shop.internal/order.placed#OrderPlaced", "EventMessage", (repo, "OrderPlaced", Dev));
        var schema = await NodeAsync("schema:amqp:rabbitmq.shop.internal/order.placed/OrderPlacedPayload@1.0.0", "Schema", (repo, "OrderPlacedPayload", Dev));
        var publishes = await EdgeAsync(publisher, channel, "Publishes", repo, Dev);
        await EdgeAsync(consumer, channel, "Consumes", repo, Dev);
        await EdgeAsync(channel, evt, "UsesPayloadSchema", repo, Dev);
        await EdgeAsync(evt, schema, "UsesPayloadSchema", repo, Dev);
        var service = CreateService();

        var result = await service.GetImpactAsync(new GraphImpactQuery(schema, GraphTraversalDirection.Upstream, 3), DevPrincipals);

        Assert.Equal("OrderPlacedPayload", result!.Start.DisplayName);
        Assert.Equal(1, result.Nodes.Single(n => n.Id == evt).Hop);
        Assert.Equal(2, result.Nodes.Single(n => n.Id == channel).Hop);
        Assert.Equal(3, result.Nodes.Single(n => n.Id == publisher).Hop);
        Assert.Equal(3, result.Nodes.Single(n => n.Id == consumer).Hop);
        Assert.Equal(4, result.Edges.Count);
        Assert.False(result.Truncated);

        var evidence = await service.GetEdgeEvidenceAsync(publishes, DevPrincipals);
        Assert.NotNull(evidence);
        Assert.True(evidence.Stale);
        Assert.Null(evidence.Snippet);
        Assert.Equal(new GraphEvidenceLocatorDto("order-service", "contracts/events.yaml", Commit, 3, 5), evidence.Edge.Evidence);
        Assert.Equal("declared", evidence.Edge.Provenance);

        var search = await service.SearchNodesAsync("OrderPlaced", DevPrincipals, 10);
        Assert.Equal(evt, search[0].Id);
        Assert.Contains(search, n => n.Id == schema);
    }

    [Fact]
    public async Task InvisibleSeedOrNoPrincipals_ReturnsNull()
    {
        var hidden = await RepoAsync("hidden-repo", Secret);
        var node = await NodeAsync("service:local/hidden", "Service", (hidden, "hidden", Secret));
        var service = CreateService();

        Assert.Null(await service.GetImpactAsync(new GraphImpactQuery(node, GraphTraversalDirection.Both, 2), DevPrincipals));
        Assert.Null(await service.GetImpactAsync(new GraphImpactQuery(Guid.NewGuid(), GraphTraversalDirection.Both, 2), DevPrincipals));
        Assert.Null(await service.GetImpactAsync(new GraphImpactQuery(node, GraphTraversalDirection.Both, 2), []));
    }

    [Fact]
    public void StatementTimeout_IsRecognizedAsTraversalTimeout()
    {
        Assert.True(PostgresServiceGraphReadService.IsTraversalTimeout(
            new PostgresException("canceling statement due to statement timeout", "ERROR", "ERROR", PostgresErrorCodes.QueryCanceled)));
        Assert.True(PostgresServiceGraphReadService.IsTraversalTimeout(new InvalidOperationException(
            "wrapped",
            new PostgresException("canceling statement due to statement timeout", "ERROR", "ERROR", "57014"))));
        Assert.False(PostgresServiceGraphReadService.IsTraversalTimeout(
            new PostgresException("syntax error", "ERROR", "ERROR", PostgresErrorCodes.SyntaxError)));
        Assert.False(PostgresServiceGraphReadService.IsTraversalTimeout(new TimeoutException()));
    }

    private static void AssertNoLeak(GraphImpactResultDto result, Guid hiddenId, params string[] hiddenTexts)
    {
        var json = JsonSerializer.Serialize(result);
        Assert.DoesNotContain(hiddenId.ToString(), json, StringComparison.OrdinalIgnoreCase);
        foreach (var text in hiddenTexts)
            Assert.DoesNotContain(text, json, StringComparison.OrdinalIgnoreCase);
    }

    private PostgresServiceGraphReadService CreateService(ServiceGraphOptions? options = null) =>
        new(
            _provider.GetRequiredService<IDbConnectionFactory>(),
            _provider.CreateScope().ServiceProvider.GetRequiredService<ICodeSnapshotReadStore>(),
            Options.Create(options ?? new ServiceGraphOptions()),
            NullLogger<PostgresServiceGraphReadService>.Instance);

    private async Task<Guid> RepoAsync(string name, params string[] principals)
    {
        var id = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_repositories
                (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals)
            VALUES (@id, @name, 'https://git.example.com/org/' || @name || '.git', 'main', @Commit, @Hash, @principals);
            """,
            new { id, name, Commit, Hash = new string('c', 64), principals });
        return id;
    }

    private async Task<Guid> NodeAsync(string key, string kind, params (Guid Repo, string Name, string Principal)[] assertions)
    {
        var id = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.ExecuteAsync(
            "INSERT INTO software_knowledge.service_nodes (id, canonical_key, node_kind) VALUES (@id, @key, @kind);",
            new { id, key, kind });
        foreach (var assertion in assertions)
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO software_knowledge.node_assertions
                    (id, node_id, repository_id, commit_sha, display_name, provenance, confidence, allowed_principals, acl_version)
                VALUES (@Id, @NodeId, @Repo, @Commit, @Name, 'declared', 1, @Principals, 1);
                """,
                new { Id = Guid.NewGuid(), NodeId = id, assertion.Repo, Commit, assertion.Name, Principals = new[] { assertion.Principal } });
        }

        return id;
    }

    private async Task<Guid> EdgeAsync(Guid from, Guid to, string kind, Guid repo, string principal)
    {
        var id = Guid.NewGuid();
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.graph_edges
                (id, from_node_id, to_node_id, edge_kind, protocol, repository_id, commit_sha, evidence_file_path,
                 evidence_start_line, evidence_end_line, provenance, confidence, allowed_principals, acl_version)
            VALUES (@id, @from, @to, @kind, 'amqp', @repo, @Commit, 'contracts/events.yaml', 3, 5, 'declared', 0.9, @Principals, 1);
            """,
            new { id, from, to, kind, repo, Commit, Principals = new[] { principal } });
        return id;
    }
}
