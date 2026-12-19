using System.Diagnostics;
using System.Text;
using Dapper;
using Hemou.Application;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Hemou.Security.Tests;

public sealed class GitRepositorySecurityAndAclTests
{
    [Fact]
    public async Task MaliciousRepositoryFixture_NeutralizesHooksFiltersSubmodulesLfsOversizedAndSymlinks_AndRedactsSecrets()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_sec_git_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var markerDir = Path.Combine(tempRoot, "markers");
            Directory.CreateDirectory(markerDir);
            var hookMarker = Path.Combine(markerDir, "hook_pwned.txt");
            var filterMarker = Path.Combine(markerDir, "filter_pwned.txt");

            var workRepo = Path.Combine(tempRoot, "work");
            var bareRepo = Path.Combine(tempRoot, "remote.git");
            Directory.CreateDirectory(workRepo);

            RunGit(workRepo, "init", "-b", "main");
            RunGit(workRepo, "config", "user.email", "test@hemou.local");
            RunGit(workRepo, "config", "user.name", "Hemou Test");

            // Normal source file
            Directory.CreateDirectory(Path.Combine(workRepo, "src"));
            await File.WriteAllTextAsync(Path.Combine(workRepo, "src", "App.cs"), "public sealed class App { }\n");

            // .gitattributes referencing a smudge/clean filter
            await File.WriteAllTextAsync(Path.Combine(workRepo, ".gitattributes"), "*.cs filter=evil\n");
            RunGit(workRepo, "config", "filter.evil.smudge", $"cmd /c echo pwned > \"{filterMarker}\"");
            RunGit(workRepo, "config", "filter.evil.clean", $"cmd /c echo pwned > \"{filterMarker}\"");

            // .gitmodules
            await File.WriteAllTextAsync(Path.Combine(workRepo, ".gitmodules"), "[submodule \"sub\"]\n\tpath = sub\n\turl = https://evil.example.com/sub.git\n");

            // LFS pointer file
            Directory.CreateDirectory(Path.Combine(workRepo, "assets"));
            await File.WriteAllTextAsync(
                Path.Combine(workRepo, "assets", "model.bin"),
                "version https://git-lfs.github.com/spec/v1\noid sha256:4d7a214614ab2935c943f9e0ff69d22eadbb8f32b1258daaa5e2ca24d17e2393\nsize 12345\n");

            // Oversized file (> 4096 bytes)
            Directory.CreateDirectory(Path.Combine(workRepo, "big"));
            await File.WriteAllTextAsync(Path.Combine(workRepo, "big", "huge.txt"), new string('x', 8192));

            RunGit(workRepo, "add", ".gitattributes", ".gitmodules", "src/App.cs", "assets/model.bin", "big/huge.txt");

            // Add escaping symlink entry (mode 120000) directly to index
            var symlinkTargetOid = RunGitWithStdin(workRepo, "../../secret.txt", "hash-object", "-w", "--stdin").Trim();
            RunGit(workRepo, "update-index", "--add", "--cacheinfo", $"120000,{symlinkTargetOid},escape_link");

            RunGit(workRepo, "commit", "-m", "malicious fixture");
            var headSha = RunGit(workRepo, "rev-parse", "HEAD").Trim();

            // Add gitlink/submodule entry (mode 160000) pointing to a commit SHA
            RunGit(workRepo, "update-index", "--add", "--cacheinfo", $"160000,{headSha},sub");
            RunGit(workRepo, "commit", "-m", "add submodule gitlink");

            RunGit(tempRoot, "clone", "--bare", workRepo, bareRepo);

            // Clear any marker created by git add during fixture setup
            if (File.Exists(filterMarker))
                File.Delete(filterMarker);

            // Plant hook in bare repo
            var hooksDir = Path.Combine(bareRepo, "hooks");
            Directory.CreateDirectory(hooksDir);
            await File.WriteAllTextAsync(
                Path.Combine(hooksDir, "post-checkout"),
                $"#!/bin/sh\necho pwned > \"{hookMarker.Replace('\\', '/')}\"\n");

            var workspaceRoot = Path.Combine(tempRoot, "workspace");
            var snapshotRoot = Path.Combine(tempRoot, "snapshots");
            const string secretToken = "ghp_superSecretTokenValue987654321";

            var loggerProvider = new CapturingLoggerProvider();
            var remoteUri = new Uri(bareRepo).AbsoluteUri;

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Hemou:CodeKnowledge:WorkspaceRoot"] = workspaceRoot,
                    ["Hemou:CodeKnowledge:SnapshotRoot"] = snapshotRoot,
                    ["Hemou:CodeKnowledge:MaxObjectBytes"] = "4096",
                    ["Hemou:CodeKnowledge:MaxFileSizeBytes"] = "4096",
                    ["Hemou:CodeKnowledge:SyncTimeoutSeconds"] = "30",
                    ["Hemou:CodeKnowledge:Repositories:0:Name"] = "malicious-repo",
                    ["Hemou:CodeKnowledge:Repositories:0:RemoteUrl"] = remoteUri,
                    ["Hemou:CodeKnowledge:Repositories:0:Branch"] = "main",
                    ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0"] = "role:dev",
                    ["Hemou:CodeKnowledge:Repositories:0:CredentialSecretName"] = "GitToken",
                    ["GitToken"] = secretToken
                })
                .Build();

            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddLogging(b =>
            {
                b.SetMinimumLevel(LogLevel.Debug);
                b.AddProvider(loggerProvider);
            });
            services.AddHemouSoftwareKnowledge(config);

            await using var provider = services.BuildServiceProvider();
            var connector = provider.GetRequiredService<IGitSyncService>();
            var configProvider = provider.GetRequiredService<ICodeRepositoryConfigProvider>();

            var spec = configProvider.GetByName("malicious-repo")!;
            var repositoryId = Guid.NewGuid();
            var result = await connector.SyncRepositoryAsync(spec, repositoryId, lastSyncedCommitSha: null);

            // Verify no malicious hook or filter executed
            Assert.False(File.Exists(hookMarker), "Git hook should never execute.");
            Assert.False(File.Exists(filterMarker), "Git smudge/clean filter should never execute.");

            // Strengthened hook/filter check: plant hooks & filters inside connector's OWN workspace bare repo,
            // push a new commit to origin, resync, and assert no marker exists.
            var connectorRepoDir = Directory.GetDirectories(workspaceRoot, "*.git").Single();
            var connectorHooksDir = Path.Combine(connectorRepoDir, "hooks");
            Directory.CreateDirectory(connectorHooksDir);
            foreach (var hookName in new[] { "reference-transaction", "post-merge", "post-checkout" })
            {
                await File.WriteAllTextAsync(
                    Path.Combine(connectorHooksDir, hookName),
                    $"#!/bin/sh\necho pwned > \"{hookMarker.Replace('\\', '/')}\"\n");
            }
            var connectorConfigFile = Path.Combine(connectorRepoDir, "config");
            RunGit(connectorRepoDir, "config", "--file", connectorConfigFile, "filter.evil.smudge", $"cmd /c echo pwned > \"{filterMarker}\"");
            RunGit(connectorRepoDir, "config", "--file", connectorConfigFile, "filter.evil.clean", $"cmd /c echo pwned > \"{filterMarker}\"");

            await File.WriteAllTextAsync(Path.Combine(workRepo, "src", "Next.cs"), "public sealed class Next { }\n");
            RunGit(workRepo, "add", "src/Next.cs");
            RunGit(workRepo, "commit", "-m", "second commit");
            RunGit(workRepo, "push", bareRepo, "main");
            if (File.Exists(filterMarker))
                File.Delete(filterMarker);

            var resyncResult = await connector.SyncRepositoryAsync(spec, repositoryId, result.CommitSha);
            Assert.Contains(resyncResult.ChangedFiles, f => f.RelativePath == "src/Next.cs");
            Assert.False(File.Exists(hookMarker), "Workspace repo hooks (reference-transaction/post-merge/post-checkout) must never execute.");
            Assert.False(File.Exists(filterMarker), "Workspace repo smudge/clean filters must never execute.");

            // Verify symlink, submodule, LFS pointer, and oversized file were all skipped
            var paths = result.ChangedFiles.Select(f => f.RelativePath).ToArray();
            Assert.Contains("src/App.cs", paths);
            Assert.DoesNotContain("escape_link", paths);
            Assert.DoesNotContain("sub", paths);
            Assert.DoesNotContain("assets/model.bin", paths);
            Assert.DoesNotContain("big/huge.txt", paths);

            // Verify secret never appears in logs
            Assert.All(loggerProvider.Entries, entry =>
                Assert.DoesNotContain(secretToken, entry, StringComparison.Ordinal));

            // Also verify secret never leaks on failed git command
            var badSpec = spec with { Branch = "nonexistent-branch-xyz" };
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                connector.SyncRepositoryAsync(badSpec, repositoryId, lastSyncedCommitSha: null));
            Assert.DoesNotContain(secretToken, ex.Message, StringComparison.Ordinal);
            Assert.All(loggerProvider.Entries, entry =>
                Assert.DoesNotContain(secretToken, entry, StringComparison.Ordinal));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task CollidingSanitizedRepositoryNames_UseIsolatedCaches_AndRepinOriginBeforeFetch()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_sec_git_cache_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var dottedRemote = CreateBareRemote(tempRoot, "dotted", "src/Billing.cs", "public sealed class DottedSecret { }\n");
            var underscoreRemote = CreateBareRemote(tempRoot, "underscore", "src/Billing.cs", "public sealed class UnderscoreSecret { }\n");
            var workspaceRoot = Path.Combine(tempRoot, "workspace");

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Hemou:CodeKnowledge:WorkspaceRoot"] = workspaceRoot,
                    ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(tempRoot, "snapshots"),
                    ["Hemou:CodeKnowledge:SyncTimeoutSeconds"] = "30"
                })
                .Build();

            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(config);
            services.AddLogging();
            services.AddHemouSoftwareKnowledge(config);
            await using var provider = services.BuildServiceProvider();
            var connector = provider.GetRequiredService<IGitSyncService>();

            var dottedSpec = new ConfiguredRepositorySpec("billing.api", new Uri(dottedRemote).AbsoluteUri, "main", ["group:billing-dotted"], null);
            var underscoreSpec = new ConfiguredRepositorySpec("billing_api", new Uri(underscoreRemote).AbsoluteUri, "main", ["group:billing-underscore"], null);
            var dottedId = Guid.NewGuid();
            var underscoreId = Guid.NewGuid();

            var dottedResult = await connector.SyncRepositoryAsync(dottedSpec, dottedId, lastSyncedCommitSha: null);
            var underscoreResult = await connector.SyncRepositoryAsync(underscoreSpec, underscoreId, lastSyncedCommitSha: null);

            Assert.Contains("DottedSecret", ReadSingleContent(dottedResult), StringComparison.Ordinal);
            Assert.DoesNotContain("UnderscoreSecret", ReadSingleContent(dottedResult), StringComparison.Ordinal);
            Assert.Contains("UnderscoreSecret", ReadSingleContent(underscoreResult), StringComparison.Ordinal);
            Assert.DoesNotContain("DottedSecret", ReadSingleContent(underscoreResult), StringComparison.Ordinal);
            Assert.NotEqual(dottedResult.CommitSha, underscoreResult.CommitSha);

            var cacheDirs = Directory.GetDirectories(workspaceRoot, "*.git").Select(Path.GetFileName).Order().ToArray();
            Assert.Equal(new[] { $"{dottedId:N}.git", $"{underscoreId:N}.git" }.Order(), cacheDirs);

            // Re-sync the same repository id against a different origin: the cached remote must be re-pinned.
            var repointedResult = await connector.SyncRepositoryAsync(dottedSpec with { RemoteUrl = underscoreSpec.RemoteUrl }, dottedId, lastSyncedCommitSha: null);
            Assert.Equal(underscoreResult.CommitSha, repointedResult.CommitSha);
            var dottedCacheDir = Path.Combine(workspaceRoot, $"{dottedId:N}.git");
            Assert.Equal(underscoreSpec.RemoteUrl, RunGit(dottedCacheDir, "--git-dir", dottedCacheDir, "config", "remote.origin.url").Trim());
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task AclRevocation_OnUnchangedCommit_PropagatesAcrossAllTablesAndChunks_WithZeroEmbeddingCalls()
    {
        var postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();
        await postgres.StartAsync();

        var tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_sec_acl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);

        try
        {
            var workRepo = Path.Combine(tempRoot, "work");
            var bareRepo = Path.Combine(tempRoot, "remote.git");
            Directory.CreateDirectory(workRepo);

            RunGit(workRepo, "init", "-b", "main");
            RunGit(workRepo, "config", "user.email", "test@hemou.local");
            RunGit(workRepo, "config", "user.name", "Hemou Test");
            await File.WriteAllTextAsync(Path.Combine(workRepo, "Service.cs"), "public class Service { }\n");
            RunGit(workRepo, "add", "Service.cs");
            RunGit(workRepo, "commit", "-m", "init");
            RunGit(tempRoot, "clone", "--bare", workRepo, bareRepo);

            var remoteUri = new Uri(bareRepo).AbsoluteUri;
            var embeddingSpy = new CountingBatchEmbeddingService();

            var inMemoryConfig = new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.GetConnectionString(),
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
                ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(tempRoot, "ws"),
                ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(tempRoot, "snaps"),
                ["Hemou:CodeKnowledge:Repositories:0:Name"] = "secure-repo",
                ["Hemou:CodeKnowledge:Repositories:0:RemoteUrl"] = remoteUri,
                ["Hemou:CodeKnowledge:Repositories:0:Branch"] = "main",
                ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0"] = "role:dev",
                ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:1"] = "user:revoked"
            };

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(inMemoryConfig)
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
            services.AddSingleton<IBatchEmbeddingService>(embeddingSpy);

            await using var provider = services.BuildServiceProvider();
            provider.GetRequiredService<DbMigrationRunner>().RunMigrations();

            Guid codeUnitId;
            string initialCommitSha;
            using (var scope = provider.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var sync1 = await mediator.Send(new SyncRepositoryCommand("secure-repo"));
                Assert.True(sync1.IsSuccess);
                Assert.Equal(1, sync1.Value.IndexedFiles);
                initialCommitSha = sync1.Value.CommitSha;
            }

            // Seed a code chunk for that code_unit to verify ACL propagation to retrieval.chunks
            await using (var conn = new NpgsqlConnection(postgres.GetConnectionString()))
            {
                await conn.OpenAsync();
                codeUnitId = await conn.ExecuteScalarAsync<Guid>(
                    "SELECT id FROM software_knowledge.code_units WHERE relative_path = 'Service.cs';");

                await conn.ExecuteAsync(
                    """
                    INSERT INTO retrieval.chunks
                        (id, document_id, source_context, source_entity_id, ordinal, content, locator, embedding_model, fts_config, allowed_principals, index_profile, token_count)
                    VALUES
                        (@id, NULL, 'code', @unitId, 0, 'public class Service { }', '{}'::jsonb, 'qwen3-embedding:0.6b', 'simple'::regconfig, ARRAY['role:dev', 'user:revoked'], 'code', 5);
                    """,
                    new { id = Guid.NewGuid(), unitId = codeUnitId });
            }

            // Revoke user:revoked in config without changing commit
            config["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:1"] = null;
            (config as IConfigurationRoot)!.Reload();
            embeddingSpy.Reset();

            using (var scope = provider.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var sync2 = await mediator.Send(new SyncRepositoryCommand("secure-repo"));
                Assert.True(sync2.IsSuccess);
                Assert.Equal(Hemou.Domain.SoftwareKnowledge.RepositorySyncChange.AclOnly, sync2.Value.ChangeKind);
                Assert.Equal(0, sync2.Value.IndexedFiles);
            }

            // Process outbox via CodeKnowledgeOutboxConsumer
            await using (var conn = new NpgsqlConnection(postgres.GetConnectionString()))
            {
                await conn.OpenAsync();
                var outboxMessages = (await conn.QueryAsync<OutboxMessageRecord>(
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
                    WHERE event_type = 'software_knowledge.repository_acl_changed.v1';
                    """)).ToArray();

                Assert.Single(outboxMessages);
                using var scope = provider.CreateScope();
                var consumers = scope.ServiceProvider.GetServices<IOutboxConsumer>();
                foreach (var consumer in consumers.Where(c => c.ConsumerName == "retrieval-code-knowledge"))
                    await consumer.ConsumeAsync(outboxMessages[0]);
            }

            // Assert 0 embedding calls
            Assert.Equal(0, embeddingSpy.CallCount);

            // Assert user:revoked is removed from repo, code_units, retrieval.chunks, ListRepositoriesQuery,
            // SearchCodeSymbolsQuery, and GetCodeSnapshotSourceQuery
            using (var scope = provider.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var revokedList = await mediator.Send(new ListRepositoriesQuery(["user:revoked"]));
                Assert.True(revokedList.IsSuccess);
                Assert.Empty(revokedList.Value);

                var revokedSymbols = await mediator.Send(new Hemou.Application.SoftwareKnowledge.Contracts.SearchCodeSymbolsQuery("Service", ["user:revoked"]));
                Assert.True(revokedSymbols.IsSuccess);
                Assert.Empty(revokedSymbols.Value);

                var revokedSnapshot = await mediator.Send(new Hemou.Application.SoftwareKnowledge.Contracts.GetCodeSnapshotSourceQuery("secure-repo", initialCommitSha, "Service.cs", ["user:revoked"]));
                Assert.True(revokedSnapshot.IsFailure);

                var devList = await mediator.Send(new ListRepositoriesQuery(["role:dev"]));
                Assert.True(devList.IsSuccess);
                Assert.Single(devList.Value);

                var devSymbols = await mediator.Send(new Hemou.Application.SoftwareKnowledge.Contracts.SearchCodeSymbolsQuery("Service", ["role:dev"]));
                Assert.True(devSymbols.IsSuccess);
                Assert.NotEmpty(devSymbols.Value);

                var devSnapshot = await mediator.Send(new Hemou.Application.SoftwareKnowledge.Contracts.GetCodeSnapshotSourceQuery("secure-repo", initialCommitSha, "Service.cs", ["role:dev"]));
                Assert.True(devSnapshot.IsSuccess);
            }

            await using (var conn = new NpgsqlConnection(postgres.GetConnectionString()))
            {
                await conn.OpenAsync();
                var unitAcl = await conn.QuerySingleAsync<string[]>(
                    "SELECT allowed_principals FROM software_knowledge.code_units WHERE id = @id;",
                    new { id = codeUnitId });
                Assert.DoesNotContain("user:revoked", unitAcl);

                var chunkAcl = await conn.QuerySingleAsync<string[]>(
                    "SELECT allowed_principals FROM retrieval.chunks WHERE source_context = 'code' AND source_entity_id = @id;",
                    new { id = codeUnitId });
                Assert.DoesNotContain("user:revoked", chunkAcl);
            }
        }
        finally
        {
            await postgres.DisposeAsync();
            TryDeleteDirectory(tempRoot);
        }
    }

    private static string CreateBareRemote(string tempRoot, string name, string relativePath, string content)
    {
        var workRepo = Path.Combine(tempRoot, $"{name}-work");
        var bareRepo = Path.Combine(tempRoot, $"{name}-remote.git");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(workRepo, relativePath))!);
        RunGit(workRepo, "init", "-b", "main");
        RunGit(workRepo, "config", "user.email", "test@hemou.local");
        RunGit(workRepo, "config", "user.name", "Hemou Test");
        File.WriteAllText(Path.Combine(workRepo, relativePath), content);
        RunGit(workRepo, "add", relativePath);
        RunGit(workRepo, "commit", "-m", $"{name} fixture");
        RunGit(tempRoot, "clone", "--bare", workRepo, bareRepo);
        return bareRepo;
    }

    private static string ReadSingleContent(GitSyncResult result) =>
        Encoding.UTF8.GetString(Assert.Single(result.ChangedFiles).ContentBytes!);

    private static string RunGit(string workingDir, params string[] args)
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
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        return stdout;
    }

    private static string RunGitWithStdin(string workingDir, string stdinContent, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var proc = Process.Start(psi)!;
        proc.StandardInput.Write(stdinContent);
        proc.StandardInput.Close();
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {stderr}");
        return stdout;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    File.SetAttributes(file, FileAttributes.Normal);
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class CountingBatchEmbeddingService : IBatchEmbeddingService
    {
        public int CallCount { get; private set; }

        public void Reset() => CallCount = 0;

        public Task<EmbeddingBatchResult> EmbedAsync(
            IReadOnlyList<string> texts,
            string profileName,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            var vectors = texts.Select(_ => new float[1024]).ToArray();
            return Task.FromResult(new EmbeddingBatchResult(vectors, 1));
        }
    }
}
