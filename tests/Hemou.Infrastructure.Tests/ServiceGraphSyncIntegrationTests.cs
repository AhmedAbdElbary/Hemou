using System.Diagnostics;
using Dapper;
using Hemou.Application;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class ServiceGraphSyncIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private string _tempRoot = null!;
    private string _workRepo = null!;
    private string _bareRepo = null!;
    private IConfigurationRoot _config = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m10_graphsync_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;

        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_m10_graph_{Guid.NewGuid():N}");
        _workRepo = Path.Combine(_tempRoot, "work");
        _bareRepo = Path.Combine(_tempRoot, "remote.git");
        CopyDirectory(Path.Combine(SamplesRoot(), "order-service"), _workRepo);
        RunGit(_workRepo, "init", "-b", "main");
        RunGit(_workRepo, "config", "user.email", "test@hemou.local");
        RunGit(_workRepo, "config", "user.name", "Hemou Test");
        RunGit(_workRepo, "config", "core.autocrlf", "false");
        RunGit(_workRepo, "add", "-A");
        RunGit(_workRepo, "commit", "-m", "initial");
        RunGit(_tempRoot, "clone", "--bare", _workRepo, _bareRepo);

        _config = new ConfigurationBuilder()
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
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(_tempRoot, "ws"),
                ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(_tempRoot, "snaps"),
                ["Hemou:CodeKnowledge:Repositories:0:Name"] = "order-service",
                ["Hemou:CodeKnowledge:Repositories:0:RemoteUrl"] = new Uri(_bareRepo).AbsoluteUri,
                ["Hemou:CodeKnowledge:Repositories:0:Branch"] = "main",
                ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0"] = "role:dev"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(_config);
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(_config);
        services.AddHemouPersistence(_config);
        services.AddHemouAuditAndOutbox(_config);
        services.AddHemouRetrieval(_config);
        services.AddHemouSoftwareKnowledge(_config);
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

        try
        {
            if (Directory.Exists(_tempRoot))
            {
                foreach (var file in Directory.EnumerateFiles(_tempRoot, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public async Task Sync_RebuildsGraphSlice_OnCommitAndAclOnlyChanges()
    {
        var first = await SyncAsync();
        Assert.Equal(RepositorySyncChange.CommitSynced, first.ChangeKind);

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var edges = (await conn.QueryAsync<(string From, string To, string Kind, string Protocol, string Path, string Principals)>(
            """
            SELECT f.canonical_key, t.canonical_key, e.edge_kind, e.protocol, e.evidence_file_path, array_to_string(e.allowed_principals, ',')
            FROM software_knowledge.graph_edges e
            JOIN software_knowledge.service_nodes f ON f.id = e.from_node_id
            JOIN software_knowledge.service_nodes t ON t.id = e.to_node_id;
            """)).ToArray();

        Assert.Contains(edges, e => e is { From: "service:local/order-service", To: "channel:amqp:rabbitmq.shop.internal/order.placed", Kind: "Publishes", Protocol: "amqp", Path: "contracts/order-placed-events.yaml" });
        Assert.Contains(edges, e => e is { To: "endpoint:http:local/inventory-service:GET /api/v1/inventory/{}", Kind: "Calls", Path: "src/Orders/InventoryClient.cs" });
        Assert.Contains(edges, e => e is { To: "endpoint:grpc:shop.billing.BillingService/Charge", Kind: "Calls", Protocol: "grpc" });
        Assert.Contains(edges, e => e is { To: "datastore:postgres/orders-db", Kind: "ReadsWrites", Protocol: "sql" });
        Assert.Contains(edges, e => e is { From: "service:local/order-service", To: "endpoint:http:local/order-service:GET /api/v1/inventory/{}", Kind: "OwnsEndpoint", Path: "contracts/inventory-api.yaml" });
        Assert.All(edges, e => Assert.Equal("role:dev", e.Principals));

        var slice = await conn.QuerySingleAsync<(string CommitSha, long AclVersion, bool IsDeleted, int EdgeCount)>(
            "SELECT commit_sha, acl_version, is_deleted, edge_count FROM software_knowledge.graph_slices;");
        Assert.Equal(first.CommitSha, slice.CommitSha);
        Assert.False(slice.IsDeleted);
        Assert.Equal(edges.Length, slice.EdgeCount);

        _config["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:1"] = "role:sre";
        _config.Reload();
        var second = await SyncAsync();
        Assert.Equal(RepositorySyncChange.AclOnly, second.ChangeKind);

        Assert.True(await conn.ExecuteScalarAsync<long>("SELECT acl_version FROM software_knowledge.graph_slices;") > slice.AclVersion);
        Assert.Equal(edges.Length, await conn.ExecuteScalarAsync<int>("SELECT count(*) FROM software_knowledge.graph_edges;"));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.graph_edges WHERE NOT ('role:sre' = ANY(allowed_principals));"));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM software_knowledge.node_assertions WHERE NOT ('role:sre' = ANY(allowed_principals));"));
    }

    private async Task<SyncRepositoryOutcome> SyncAsync()
    {
        using var scope = _provider.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new SyncRepositoryCommand("order-service"));
        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.ToString());
        return result.Value;
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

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

    private static void RunGit(string workingDir, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)!;
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
    }
}
