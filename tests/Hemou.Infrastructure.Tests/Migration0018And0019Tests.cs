using Dapper;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0018And0019Tests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string CommitSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly string Hash = new('c', 64);

    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m10_mig_{Guid.NewGuid():N}";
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
    public async Task Migration0018_EnforcesCanonicalIdentity_PerRepoAssertions_Checks_AndCascades()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var repoA = await InsertRepositoryAsync(conn, "order-service");
        var repoB = await InsertRepositoryAsync(conn, "billing-service");

        var service = await InsertNodeAsync(conn, "service:local/order-service", "Service");
        var channel = await InsertNodeAsync(conn, "channel:amqp:rabbitmq/order.placed", "Channel");

        var dupKey = await Assert.ThrowsAsync<PostgresException>(() => InsertNodeAsync(conn, "service:local/order-service", "Service"));
        Assert.Equal("23505", dupKey.SqlState);
        var badKind = await Assert.ThrowsAsync<PostgresException>(() => InsertNodeAsync(conn, "repo:x", "Repository"));
        Assert.Equal("23514", badKind.SqlState);

        await InsertAssertionAsync(conn, channel, repoA, "declared", 1.0f);
        await InsertAssertionAsync(conn, channel, repoB, "inferred", 0.9f);
        var dupAssertion = await Assert.ThrowsAsync<PostgresException>(() => InsertAssertionAsync(conn, channel, repoA, "declared", 1.0f));
        Assert.Equal("23505", dupAssertion.SqlState);
        var badProvenance = await Assert.ThrowsAsync<PostgresException>(() => InsertAssertionAsync(conn, service, repoA, "guessed", 0.5f));
        Assert.Equal("23514", badProvenance.SqlState);
        var badConfidence = await Assert.ThrowsAsync<PostgresException>(() => InsertAssertionAsync(conn, service, repoA, "declared", 1.5f));
        Assert.Equal("23514", badConfidence.SqlState);

        await InsertEdgeAsync(conn, service, channel, "Publishes", "amqp", repoA);
        var dupEdge = await Assert.ThrowsAsync<PostgresException>(() => InsertEdgeAsync(conn, service, channel, "Publishes", "amqp", repoA));
        Assert.Equal("23505", dupEdge.SqlState);
        await InsertEdgeAsync(conn, service, channel, "Publishes", "amqp", repoB);
        var selfLoop = await Assert.ThrowsAsync<PostgresException>(() => InsertEdgeAsync(conn, service, service, "Calls", "http", repoA));
        Assert.Equal("23514", selfLoop.SqlState);
        var badProtocol = await Assert.ThrowsAsync<PostgresException>(() => InsertEdgeAsync(conn, channel, service, "Calls", "smtp", repoA));
        Assert.Equal("23514", badProtocol.SqlState);

        await conn.ExecuteAsync("DELETE FROM software_knowledge.code_repositories WHERE id = @repoA;", new { repoA });

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.node_assertions WHERE repository_id = @repoA;", new { repoA }));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.graph_edges WHERE repository_id = @repoA;", new { repoA }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.node_assertions WHERE repository_id = @repoB;", new { repoB }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.graph_edges WHERE repository_id = @repoB;", new { repoB }));
    }

    [Fact]
    public async Task Migration0019_AddsTraversalAndAclIndexes_AndTombstoneSliceTable()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var indexes = (await conn.QueryAsync<string>(
            """
            SELECT indexname FROM pg_indexes
            WHERE schemaname = 'software_knowledge'
              AND tablename IN ('service_nodes', 'node_assertions', 'graph_edges', 'graph_slices');
            """))
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("ix_node_assertions_allowed_principals_gin", indexes);
        Assert.Contains("ix_graph_edges_allowed_principals_gin", indexes);
        Assert.Contains("ix_graph_edges_from_node_id", indexes);
        Assert.Contains("ix_graph_edges_to_node_id", indexes);
        Assert.Contains("ix_node_assertions_repository_id", indexes);
        Assert.Contains("uq_service_nodes_canonical_key", indexes);
        Assert.Contains("uq_node_assertions_node_repository", indexes);

        var unknownRepo = Guid.NewGuid();
        await conn.ExecuteAsync(
            "INSERT INTO software_knowledge.graph_slices (repository_id, commit_sha, acl_version, is_deleted) VALUES (@unknownRepo, NULL, 3, true);",
            new { unknownRepo });
        Assert.True(await conn.ExecuteScalarAsync<bool>(
            "SELECT is_deleted FROM software_knowledge.graph_slices WHERE repository_id = @unknownRepo;", new { unknownRepo }));
    }

    private static async Task<Guid> InsertRepositoryAsync(NpgsqlConnection conn, string name)
    {
        var id = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_repositories
                (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals)
            VALUES (@id, @name, 'https://git.example.com/org/' || @name || '.git', 'main', @CommitSha, @Hash, ARRAY['role:dev']);
            """,
            new { id, name, CommitSha, Hash });
        return id;
    }

    private static async Task<Guid> InsertNodeAsync(NpgsqlConnection conn, string key, string kind)
    {
        var id = Guid.NewGuid();
        await conn.ExecuteAsync(
            "INSERT INTO software_knowledge.service_nodes (id, canonical_key, node_kind) VALUES (@id, @key, @kind);",
            new { id, key, kind });
        return id;
    }

    private static Task InsertAssertionAsync(NpgsqlConnection conn, Guid nodeId, Guid repoId, string provenance, float confidence) =>
        conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.node_assertions
                (id, node_id, repository_id, commit_sha, display_name, provenance, confidence, allowed_principals, acl_version)
            VALUES (@id, @nodeId, @repoId, @CommitSha, 'node', @provenance, @confidence, ARRAY['role:dev'], 1);
            """,
            new { id = Guid.NewGuid(), nodeId, repoId, CommitSha, provenance, confidence });

    private static Task InsertEdgeAsync(NpgsqlConnection conn, Guid from, Guid to, string kind, string protocol, Guid repoId) =>
        conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.graph_edges
                (id, from_node_id, to_node_id, edge_kind, protocol, repository_id, commit_sha,
                 evidence_file_path, evidence_start_line, evidence_end_line, provenance, confidence, allowed_principals, acl_version)
            VALUES (@id, @from, @to, @kind, @protocol, @repoId, @CommitSha, 'contracts/a.yaml', 1, 2, 'declared', 1, ARRAY['role:dev'], 1);
            """,
            new { id = Guid.NewGuid(), from, to, kind, protocol, repoId, CommitSha });
}
