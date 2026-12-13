using System.Diagnostics;
using Dapper;
using Hemou.Application;
using Hemou.Application.SoftwareKnowledge;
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
public sealed class GitContractSyncTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string OpenApiSpec = """
        openapi: 3.0.3
        info: { title: Orders, version: '1.0.0' }
        security:
          - bearer: []
        components:
          securitySchemes:
            bearer: { type: http, scheme: bearer }
        paths:
          /orders:
            get:
              operationId: listOrders
              responses:
                '200':
                  description: ok
                  content:
                    application/json:
                      schema:
                        $ref: 'schemas/order.yaml#/Order'
          /health:
            get:
              operationId: health
              security: []
              responses:
                '200': { description: ok }
        """;

    private string _dbName = null!;
    private string _connectionString = null!;
    private string _tempRoot = null!;
    private string _workRepo = null!;
    private string _bareRepo = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m9_sync_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;

        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_m9_contracts_{Guid.NewGuid():N}");
        _workRepo = Path.Combine(_tempRoot, "work");
        _bareRepo = Path.Combine(_tempRoot, "remote.git");
        Directory.CreateDirectory(Path.Combine(_workRepo, "schemas"));

        RunGit(_workRepo, "init", "-b", "main");
        RunGit(_workRepo, "config", "user.email", "test@hemou.local");
        RunGit(_workRepo, "config", "user.name", "Hemou Test");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "openapi.yaml"), OpenApiSpec);
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "schemas", "order.yaml"), "Order:\n  type: object\n  properties:\n    id: { type: string }\n");
        RunGit(_workRepo, "add", "-A");
        RunGit(_workRepo, "commit", "-m", "initial contract");
        RunGit(_tempRoot, "clone", "--bare", _workRepo, _bareRepo);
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
    public async Task Sync_IndexesContract_ReindexesOnDependencyChange_AndRemovesDeletedContract()
    {
        await SyncAsync();

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var contract = await conn.QuerySingleAsync<(Guid Id, string Kind, string Fingerprint, long AclVersion)>(
            "SELECT id, contract_kind, dependency_fingerprint, acl_version FROM software_knowledge.api_contracts WHERE relative_path = 'openapi.yaml';");
        Assert.Equal("OpenApi", contract.Kind);
        Assert.Equal(1, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM software_knowledge.api_contracts;"));

        var auth = (await conn.QueryAsync<(string Identifier, string Auth)>(
            "SELECT identifier, effective_auth_requirements_json::text FROM software_knowledge.api_operations WHERE api_contract_id = @Id ORDER BY identifier;",
            new { contract.Id })).ToDictionary(r => r.Identifier, r => r.Auth);
        Assert.Equal(["health", "listOrders"], auth.Keys);
        Assert.Contains("anonymous", auth["health"]);
        Assert.Contains("bearer", auth["listOrders"]);
        Assert.Equal(1, await CountEventsAsync(conn, "software_knowledge.api_contract_indexed.v1"));

        // Only the referenced schema changes: the spec must be re-indexed from the committed snapshot bundle.
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "schemas", "order.yaml"), "Order:\n  type: object\n  properties:\n    id: { type: string }\n    total: { type: number }\n");
        CommitAndPush("change referenced schema");
        await SyncAsync();

        var fingerprint = await conn.ExecuteScalarAsync<string>(
            "SELECT dependency_fingerprint FROM software_knowledge.api_contracts WHERE id = @Id;", new { contract.Id });
        Assert.NotEqual(contract.Fingerprint, fingerprint);
        Assert.Equal(2, await CountEventsAsync(conn, "software_knowledge.api_contract_indexed.v1"));
        Assert.Contains("total", await conn.ExecuteScalarAsync<string>(
            "SELECT response_schema_json::text FROM software_knowledge.api_operations WHERE api_contract_id = @Id AND identifier = 'listOrders';",
            new { contract.Id }));

        File.Delete(Path.Combine(_workRepo, "openapi.yaml"));
        CommitAndPush("remove contract");
        await SyncAsync();

        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM software_knowledge.api_contracts;"));
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM software_knowledge.api_operations;"));
        Assert.Equal(1, await CountEventsAsync(conn, "software_knowledge.api_contract_removed.v1"));
    }

    private static Task<int> CountEventsAsync(NpgsqlConnection conn, string eventType) =>
        conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE event_type = @eventType;", new { eventType });

    private async Task SyncAsync()
    {
        using var scope = _provider.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<IMediator>().Send(new SyncRepositoryCommand("order-service"));
        Assert.True(result.IsSuccess);
    }

    private void CommitAndPush(string message)
    {
        RunGit(_workRepo, "add", "-A");
        RunGit(_workRepo, "commit", "-m", message);
        RunGit(_workRepo, "push", _bareRepo, "main");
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
