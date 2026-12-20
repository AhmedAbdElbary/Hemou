using Dapper;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge.Graph;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge.Graph;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class ServiceGraphRepositoryTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private static readonly CommitSha CommitA = CommitSha.Parse(new string('a', 40));
    private static readonly CommitSha CommitB = CommitSha.Parse(new string('b', 40));
    private static readonly CanonicalNodeKey OrderService = CanonicalNodeKey.Service("local", "order-service");
    private static readonly CanonicalNodeKey BillingService = CanonicalNodeKey.Service("local", "billing-service");
    private static readonly CanonicalNodeKey Channel = CanonicalNodeKey.Channel(GraphProtocol.Amqp, "rabbitmq.shop.internal", "order.placed");
    private static readonly string[] Principals = ["role:Engineer"];

    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m10_graph_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;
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
    public async Task ReplaceSlice_SharesCanonicalNodes_AndReplacesOnlyItsOwnRepositoryRows()
    {
        var orderRepo = await InsertRepositoryAsync("order-service");
        var billingRepo = await InsertRepositoryAsync("billing-service");

        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(PublisherSlice(orderRepo, CommitA), 1));
        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(ConsumerSlice(billingRepo), 1));

        await using var conn = await OpenAsync();
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.service_nodes WHERE canonical_key = @Value;", new { Channel.Value }));
        Assert.Equal(2, await conn.ExecuteScalarAsync<int>(
            """
            SELECT count(*) FROM software_knowledge.node_assertions a
            JOIN software_knowledge.service_nodes n ON n.id = a.node_id
            WHERE n.canonical_key = @Value;
            """,
            new { Channel.Value }));

        var resync = RepositoryGraphSlice.Create(
            RepoId.From(orderRepo),
            CommitB,
            [new NodeAssertion(OrderService, "order-service", GraphProvenance.Declared, 1.0)],
            []);
        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(resync, 2));

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.graph_edges WHERE repository_id = @orderRepo;", new { orderRepo }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.node_assertions WHERE repository_id = @orderRepo;", new { orderRepo }));
        var billingEdge = await conn.QuerySingleAsync<(string Kind, string Protocol, string Provenance, string[] Principals, long AclVersion)>(
            """
            SELECT edge_kind, protocol, provenance, allowed_principals, acl_version
            FROM software_knowledge.graph_edges WHERE repository_id = @billingRepo;
            """,
            new { billingRepo });
        Assert.Equal(("Consumes", "amqp", "declared"), (billingEdge.Kind, billingEdge.Protocol, billingEdge.Provenance));
        Assert.Equal(Principals, billingEdge.Principals);
        Assert.Equal(1, billingEdge.AclVersion);
        Assert.Equal(2, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.node_assertions WHERE repository_id = @billingRepo;", new { billingRepo }));

        var slice = await conn.QuerySingleAsync<(string CommitSha, long AclVersion, bool IsDeleted, int NodeCount, int EdgeCount)>(
            "SELECT commit_sha, acl_version, is_deleted, node_count, edge_count FROM software_knowledge.graph_slices WHERE repository_id = @orderRepo;",
            new { orderRepo });
        Assert.Equal((CommitB.Value, 2L, false, 1, 0), slice);
    }

    [Fact]
    public async Task ReplaceSlice_PersistsEvidenceMetadataAndAliases()
    {
        var orderRepo = await InsertRepositoryAsync("order-service");
        var slice = RepositoryGraphSlice.Create(
            RepoId.From(orderRepo),
            CommitA,
            [new NodeAssertion(OrderService, "order-service", GraphProvenance.Declared, 1.0, Evidence(CommitA, 3), ["orders", "order-service"], """{"team":"orders"}""")],
            [new GraphEdge(OrderService, Channel, GraphEdgeKind.Publishes, GraphProtocol.Amqp, Evidence(CommitA, 12), GraphProvenance.Declared, 1.0)]);

        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(slice, 1));

        await using var conn = await OpenAsync();
        var row = await conn.QuerySingleAsync<(string[] Aliases, string Metadata, string Path, int Start, string Kind)>(
            """
            SELECT a.aliases, a.metadata_json::text, a.evidence_file_path, a.evidence_start_line, n.node_kind
            FROM software_knowledge.node_assertions a
            JOIN software_knowledge.service_nodes n ON n.id = a.node_id
            WHERE n.canonical_key = @Value;
            """,
            new { OrderService.Value });
        Assert.Equal(["order-service", "orders"], row.Aliases);
        Assert.Contains("orders", row.Metadata, StringComparison.Ordinal);
        Assert.Equal(("contracts/events.yaml", 3, "Service"), (row.Path, row.Start, row.Kind));

        var channelAssertion = await conn.QuerySingleAsync<(string Provenance, int? Start)>(
            """
            SELECT a.provenance, a.evidence_start_line FROM software_knowledge.node_assertions a
            JOIN software_knowledge.service_nodes n ON n.id = a.node_id WHERE n.canonical_key = @Value;
            """,
            new { Channel.Value });
        Assert.Equal(("inferred", (int?)12), channelAssertion);
    }

    [Fact]
    public async Task ReplaceSlice_SkipsStaleAclVersion()
    {
        var orderRepo = await InsertRepositoryAsync("order-service");
        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(PublisherSlice(orderRepo, CommitA), 5));

        var older = RepositoryGraphSlice.Create(RepoId.From(orderRepo), CommitB, [], []);
        Assert.Equal(GraphSliceWriteStatus.SkippedStale, await ReplaceAsync(older, 4));
        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(PublisherSlice(orderRepo, CommitB), 5));

        await using var conn = await OpenAsync();
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.graph_edges WHERE repository_id = @orderRepo;", new { orderRepo }));
        Assert.Equal(CommitB.Value, await conn.ExecuteScalarAsync<string>(
            "SELECT commit_sha FROM software_knowledge.graph_slices WHERE repository_id = @orderRepo;", new { orderRepo }));
    }

    [Fact]
    public async Task RemoveSlice_WritesTombstone_ThatOnlyNewerVersionsOverride()
    {
        var orderRepo = await InsertRepositoryAsync("order-service");
        var billingRepo = await InsertRepositoryAsync("billing-service");
        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(PublisherSlice(orderRepo, CommitA), 3));
        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(ConsumerSlice(billingRepo), 1));

        Assert.Equal(GraphSliceWriteStatus.Applied, await RemoveAsync(orderRepo, 3));
        Assert.Equal(GraphSliceWriteStatus.SkippedStale, await ReplaceAsync(PublisherSlice(orderRepo, CommitB), 3));
        Assert.Equal(GraphSliceWriteStatus.SkippedStale, await RemoveAsync(orderRepo, 2));

        await using var conn = await OpenAsync();
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.node_assertions WHERE repository_id = @orderRepo;", new { orderRepo }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.graph_edges WHERE repository_id = @billingRepo;", new { billingRepo }));
        var tombstone = await conn.QuerySingleAsync<(string? CommitSha, bool IsDeleted, int NodeCount)>(
            "SELECT commit_sha, is_deleted, node_count FROM software_knowledge.graph_slices WHERE repository_id = @orderRepo;",
            new { orderRepo });
        Assert.Equal(((string?)null, true, 0), tombstone);

        Assert.Equal(GraphSliceWriteStatus.Applied, await ReplaceAsync(PublisherSlice(orderRepo, CommitB), 4));
        Assert.False(await conn.ExecuteScalarAsync<bool>(
            "SELECT is_deleted FROM software_knowledge.graph_slices WHERE repository_id = @orderRepo;", new { orderRepo }));
    }

    private static RepositoryGraphSlice ConsumerSlice(Guid billingRepo) =>
        RepositoryGraphSlice.Create(
            RepoId.From(billingRepo),
            CommitA,
            [new NodeAssertion(BillingService, "billing-service", GraphProvenance.Declared, 1.0)],
            [new GraphEdge(BillingService, Channel, GraphEdgeKind.Consumes, GraphProtocol.Amqp, Evidence(CommitA, 7), GraphProvenance.Declared, 1.0)]);

    private static RepositoryGraphSlice PublisherSlice(Guid orderRepo, CommitSha commit) =>
        RepositoryGraphSlice.Create(
            RepoId.From(orderRepo),
            commit,
            [new NodeAssertion(OrderService, "order-service", GraphProvenance.Declared, 1.0)],
            [new GraphEdge(OrderService, Channel, GraphEdgeKind.Publishes, GraphProtocol.Amqp, Evidence(commit, 5), GraphProvenance.Declared, 1.0)]);

    private static EvidenceLocator Evidence(CommitSha commit, int line) =>
        new(RelativePath.Parse("contracts/events.yaml"), commit, new LineRange(line, line));

    private Task<GraphSliceWriteStatus> ReplaceAsync(RepositoryGraphSlice slice, long aclVersion) =>
        InTransactionAsync(repository => repository.ReplaceSliceAsync(slice, Principals, aclVersion, CancellationToken.None));

    private Task<GraphSliceWriteStatus> RemoveAsync(Guid repositoryId, long aclVersion) =>
        InTransactionAsync(repository => repository.RemoveSliceAsync(RepoId.From(repositoryId), aclVersion, CancellationToken.None));

    private async Task<GraphSliceWriteStatus> InTransactionAsync(Func<IServiceGraphRepository, Task<GraphSliceWriteStatus>> action)
    {
        await using var scope = _provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<IDbSession>();
        await using var conn = await OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        session.Attach(conn, tx);
        var repository = new DapperServiceGraphRepository(
            session,
            Options.Create(new ServiceGraphOptions()),
            NullLogger<DapperServiceGraphRepository>.Instance);

        var status = await action(repository);
        await tx.CommitAsync();
        session.Clear();
        return status;
    }

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        return conn;
    }

    private async Task<Guid> InsertRepositoryAsync(string name)
    {
        var id = Guid.NewGuid();
        await using var conn = await OpenAsync();
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_repositories
                (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals)
            VALUES (@id, @name, 'https://git.example.com/org/' || @name || '.git', 'main', @CommitSha, @Hash, ARRAY['role:dev']);
            """,
            new { id, name, CommitSha = CommitA.Value, Hash = new string('c', 64) });
        return id;
    }
}
