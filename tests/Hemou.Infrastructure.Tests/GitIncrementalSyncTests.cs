using System.Diagnostics;
using Dapper;
using Hemou.Application;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class GitIncrementalSyncTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private string _tempRoot = null!;
    private string _workRepo = null!;
    private string _bareRepo = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m8_sync_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        var builder = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = _dbName
        };
        _connectionString = builder.ConnectionString;

        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_m8_inc_{Guid.NewGuid():N}");
        _workRepo = Path.Combine(_tempRoot, "work");
        _bareRepo = Path.Combine(_tempRoot, "remote.git");
        Directory.CreateDirectory(_workRepo);

        RunGit(_workRepo, "init", "-b", "main");
        RunGit(_workRepo, "config", "user.email", "test@hemou.local");
        RunGit(_workRepo, "config", "user.name", "Hemou Test");

        Directory.CreateDirectory(Path.Combine(_workRepo, "src"));
        Directory.CreateDirectory(Path.Combine(_workRepo, "dist"));
        Directory.CreateDirectory(Path.Combine(_workRepo, "assets"));

        await File.WriteAllTextAsync(Path.Combine(_workRepo, ".gitignore"), "*.log\ndist/\n");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "debug.log"), "ignored log\n");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "dist", "bundle.js"), "console.log('ignored');\n");
        await File.WriteAllBytesAsync(Path.Combine(_workRepo, "assets", "logo.png"), [0x89, 0x50, 0x4E, 0x47, 0x00, 0x00, 0x01]);
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "src", "Order.cs"), "public class Order { }\n");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "src", "Legacy.cs"), "public class Legacy { }\n");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "src", "Unchanged.cs"), "public class Unchanged { }\n");

        RunGit(_workRepo, "add", "-A", "-f");
        RunGit(_workRepo, "commit", "-m", "initial commit");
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
        services.AddHemouKnowledgeChunking(config);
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
    public async Task IncrementalSync_HonorsGitIgnoreAndSkipsBinaries_ProcessesOnlyChangedAndDeletedFiles_AndRetainsSnapshots()
    {
        string commit1;
        using (var scope = _provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var res1 = await mediator.Send(new SyncRepositoryCommand("order-service"));
            Assert.True(res1.IsSuccess);
            commit1 = res1.Value.CommitSha;
            Assert.Equal(4, res1.Value.IndexedFiles); // .gitignore, Order.cs, Legacy.cs, Unchanged.cs
            Assert.Equal(0, res1.Value.RemovedFiles);
            Assert.True(res1.Value.SkippedFiles >= 3); // debug.log, dist/bundle.js, assets/logo.png
        }

        Guid legacyUnitId;
        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var unitPaths = (await conn.QueryAsync<string>(
                "SELECT relative_path FROM software_knowledge.code_units ORDER BY relative_path;")).ToArray();

            Assert.Contains("src/Order.cs", unitPaths);
            Assert.Contains("src/Legacy.cs", unitPaths);
            Assert.Contains("src/Unchanged.cs", unitPaths);
            Assert.DoesNotContain("debug.log", unitPaths);
            Assert.DoesNotContain("dist/bundle.js", unitPaths);
            Assert.DoesNotContain("assets/logo.png", unitPaths);

            legacyUnitId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM software_knowledge.code_units WHERE relative_path = 'src/Legacy.cs';");

            // Seed a chunk for Legacy.cs to verify CodeUnitRemovedV1 cleans up retrieval.chunks
            await conn.ExecuteAsync(
                """
                INSERT INTO retrieval.chunks
                    (id, document_id, source_context, source_entity_id, ordinal, content, locator, embedding_model, fts_config, allowed_principals, index_profile, token_count)
                VALUES
                    (@id, NULL, 'code', @unitId, 0, 'public class Legacy { }', '{}'::jsonb, 'qwen3-embedding:0.6b', 'simple'::regconfig, ARRAY['role:dev'], 'code', 5);
                """,
                new { id = Guid.NewGuid(), unitId = legacyUnitId });
        }

        // Second commit: modify Order.cs, delete Legacy.cs, leave Unchanged.cs untouched
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "src", "Order.cs"), "public class Order { public int Id { get; set; } }\n");
        File.Delete(Path.Combine(_workRepo, "src", "Legacy.cs"));
        RunGit(_workRepo, "add", "-A");
        RunGit(_workRepo, "commit", "-m", "modify Order and delete Legacy");
        RunGit(_workRepo, "push", _bareRepo, "main");

        using (var scope = _provider.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var res2 = await mediator.Send(new SyncRepositoryCommand("order-service"));
            Assert.True(res2.IsSuccess);
            Assert.NotEqual(commit1, res2.Value.CommitSha);
            Assert.Equal(1, res2.Value.IndexedFiles); // Only Order.cs
            Assert.Equal(1, res2.Value.RemovedFiles); // Only Legacy.cs
        }

        // Consume CodeUnitRemovedV1 via CodeKnowledgeOutboxConsumer
        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var removedMsg = await conn.QuerySingleAsync<OutboxMessageRecord>(
                """
                SELECT
                    id AS Id,
                    event_id AS EventId,
                    occurred_at AS OccurredAtUtc,
                    event_type AS EventType,
                    schema_version AS SchemaVersion,
                    payload_json::text AS PayloadJson,
                    correlation_id AS CorrelationId,
                    attempt_count AS AttemptCount
                FROM hemou_meta.outbox_messages
                WHERE event_type = 'software_knowledge.code_unit_removed.v1';
                """);

            using var scope = _provider.CreateScope();
            var consumer = scope.ServiceProvider.GetServices<IOutboxConsumer>()
                .Single(c => c.ConsumerName == "retrieval-code-knowledge");
            await consumer.ConsumeAsync(removedMsg);

            // Legacy.cs removed from code_units and retrieval.chunks
            var remainingLegacyUnits = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM software_knowledge.code_units WHERE relative_path = 'src/Legacy.cs';");
            Assert.Equal(0, remainingLegacyUnits);

            var remainingLegacyChunks = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM retrieval.chunks WHERE source_context = 'code' AND source_entity_id = @unitId;",
                new { unitId = legacyUnitId });
            Assert.Equal(0, remainingLegacyChunks);

            // Unchanged.cs still at commit1
            var unchangedCommit = await conn.ExecuteScalarAsync<string>(
                "SELECT commit_sha FROM software_knowledge.code_units WHERE relative_path = 'src/Unchanged.cs';");
            Assert.Equal(commit1, unchangedCommit);

            // Offline snapshot for Legacy.cs at commit1 is RETAINED
            var retainedSnapshots = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM software_knowledge.code_snapshots WHERE commit_sha = @commit1 AND relative_path = 'src/Legacy.cs';",
                new { commit1 });
            Assert.Equal(1, retainedSnapshots);
        }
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
