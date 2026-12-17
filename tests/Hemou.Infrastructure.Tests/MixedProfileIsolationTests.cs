using System.Collections.Concurrent;
using System.Text.Json;
using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.SoftwareKnowledge;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Audit;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Hemou.Infrastructure.SoftwareKnowledge;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class MixedProfileIsolationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string DocsModel = "model-docs-a";
    private const int DocsDims = 1024;
    private const string CodeModel = "model-code-b";
    private const int CodeDims = 768;

    private string _dbName = null!;
    private string _connectionString = null!;
    private string _tempRoot = null!;
    private string _bareRepo = null!;
    private ServiceProvider _provider = null!;
    private RecordingModelEmbeddingGenerator _embeddingGenerator = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m8_mix_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = _dbName
        }.ConnectionString;

        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-m8-mix-{Guid.NewGuid():N}");
        _bareRepo = Path.Combine(_tempRoot, "remote.git");
        Directory.CreateDirectory(_tempRoot);

        CreateSampleBareRepo(_bareRepo);

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = _connectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
                ["Hemou:Ai:Provider"] = "Ollama",
                ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                ["Hemou:Ai:EmbeddingModel"] = DocsModel,
                ["Hemou:Ai:EmbeddingDimensions"] = DocsDims.ToString(),
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = DocsModel,
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = DocsDims.ToString(),
                ["Hemou:Knowledge:IndexProfiles:docs:FullTextConfig"] = "english",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:TargetTokens"] = "400",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:docs:Chunking:OverlapTokens"] = "50",
                ["Hemou:Knowledge:IndexProfiles:code:EmbeddingModel"] = CodeModel,
                ["Hemou:Knowledge:IndexProfiles:code:EmbeddingDimensions"] = CodeDims.ToString(),
                ["Hemou:Knowledge:IndexProfiles:code:FullTextConfig"] = "simple",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:TargetTokens"] = "300",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:code:Chunking:OverlapTokens"] = "40",
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(_tempRoot, "ws"),
                ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(_tempRoot, "snaps"),
                ["Hemou:CodeKnowledge:Repositories:0:Name"] = "order-service",
                ["Hemou:CodeKnowledge:Repositories:0:RemoteUrl"] = new Uri(_bareRepo).AbsoluteUri,
                ["Hemou:CodeKnowledge:Repositories:0:Branch"] = "main",
                ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0"] = "role:dev"
            })
            .Build();

        _embeddingGenerator = new RecordingModelEmbeddingGenerator(modelId => modelId switch
        {
            DocsModel => DocsDims,
            CodeModel => CodeDims,
            _ => DocsDims
        });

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
        services.Replace(ServiceDescriptor.Singleton<IEmbeddingGenerator<string, Embedding<float>>>(_embeddingGenerator));

        _provider = services.BuildServiceProvider();
        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync(
                "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = @dbName AND pid <> pg_backend_pid();",
                new { dbName = _dbName });
            await adminConn.ExecuteAsync($"DROP DATABASE IF EXISTS \"{_dbName}\";");
        }

        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task DocsAndCodeProfiles_UseDistinctModelsAndDimensions_WithStrictSqlAndMismatchIsolation()
    {
        // 1. Index a docs chunk (1024 dims, model-docs-a)
        var docId = Guid.NewGuid();
        var batchService = _provider.GetRequiredService<IBatchEmbeddingService>();
        var docEmbed = await batchService.EmbedAsync(["ApprovalRequest specification clause"], "docs");
        Assert.Single(docEmbed.Vectors);
        Assert.Equal(DocsDims, docEmbed.Vectors[0].Length);

        await using (var scope = _provider.CreateAsyncScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();
            await uow.BeginAsync();
            await writer.UpsertDocumentMetadataAsync(
                new DocumentMetadataProjectionInput(docId, "Spec-01", "Generic", "sharepoint", null, true, ["role:dev"], new Dictionary<string, string>()));
            await writer.ReplaceDocumentChunksAsync(
                docId,
                [new ChunkProjectionInput(0, "ApprovalRequest specification clause", docEmbed.Vectors[0], 5, new ChunkLocatorDto(PageNumber: 1))],
                ["role:dev"],
                "docs");
            await uow.CommitAsync();
        }

        // 2. Sync code repository and process CodeUnitIndexedV1 (768 dims, model-code-b)
        await using (var scope = _provider.CreateAsyncScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var sync = await sender.Send(new SyncRepositoryCommand("order-service", "role:admin"));
            Assert.True(sync.IsSuccess);
            Assert.Equal(1, sync.Value.IndexedFiles);
        }

        var consumer = _provider.GetServices<IOutboxConsumer>().OfType<CodeKnowledgeOutboxConsumer>().Single();
        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var msgs = (await conn.QueryAsync<OutboxMessageRecord>(
                """
                SELECT id AS Id, event_id AS EventId, event_type AS EventType, schema_version AS SchemaVersion,
                       occurred_at AS OccurredAtUtc, correlation_id AS CorrelationId,
                       attempt_count AS AttemptCount, payload_json::text AS PayloadJson
                FROM hemou_meta.outbox_messages
                WHERE event_type = 'software_knowledge.code_unit_indexed.v1'
                ORDER BY id ASC;
                """)).ToArray();

            Assert.NotEmpty(msgs);
            foreach (var msg in msgs)
                await consumer.ConsumeAsync(msg);
        }

        // 3. Query docs and code profiles via HybridSearchQuery
        _embeddingGenerator.RecordedCalls.Clear();
        await using (var scope = _provider.CreateAsyncScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();

            var docsResult = await sender.Send(new HybridSearchQuery("ApprovalRequest", ["role:dev"], IndexProfile: "docs"));
            Assert.Single(docsResult.Hits);
            Assert.Equal(docId, docsResult.Hits[0].DocumentId);
            Assert.Null(docsResult.Hits[0].CodeLocator);

            var codeResult = await sender.Send(new HybridSearchQuery("ApprovalRequest", ["role:dev"], IndexProfile: "code"));
            Assert.Single(codeResult.Hits);
            Assert.NotNull(codeResult.Hits[0].CodeLocator);
            Assert.Equal("order-service", codeResult.Hits[0].CodeLocator!.Repo);
            Assert.Equal("src/ApprovalRequest.cs", codeResult.Hits[0].CodeLocator!.Path);
        }

        Assert.Equal([(DocsModel, DocsDims), (CodeModel, CodeDims)], _embeddingGenerator.RecordedCalls.ToArray());

        // 4. Cross-profile dimension mismatch throws EmbeddingDimensionMismatchException
        var wrongGenerator = new RecordingModelEmbeddingGenerator(_ => DocsDims); // returns 1024 even for code (expects 768)
        var wrongBatchService = new BatchEmbeddingService(
            wrongGenerator,
            _provider.GetRequiredService<IIndexProfileProvider>(),
            _provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<EmbeddingBatchOptions>>());

        var ex = await Assert.ThrowsAsync<EmbeddingDimensionMismatchException>(() =>
            wrongBatchService.EmbedAsync(["test"], "code"));
        Assert.Equal("code", ex.ProfileName);
        Assert.Equal(CodeDims, ex.ExpectedDimensions);
        Assert.Equal(DocsDims, ex.ActualDimensions);
    }

    [Fact]
    public async Task DelayedCodeUnitIndexed_WithOlderAclVersion_NeverRestoresRevokedPrincipal()
    {
        var consumer = _provider.GetServices<IOutboxConsumer>().OfType<CodeKnowledgeOutboxConsumer>().Single();
        var repositoryId = Guid.NewGuid();
        var codeUnitId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var revoked = new RepositoryAclChangedV1(
            Guid.NewGuid(), now, "role:admin", "corr-acl", repositoryId, "billing-service", "fp-v2",
            ["group:b"], [codeUnitId], AclVersion: 2);
        var delayedIndexed = new CodeUnitIndexedV1(
            Guid.NewGuid(), now.AddSeconds(-30), "role:admin", "corr-index", codeUnitId, repositoryId, "billing-service",
            "src/Invoice.cs", "abc123", "csharp", ["group:a", "group:b"], AclVersion: 1,
            Chunks: [new CodeUnitChunkPayloadV1(0, "billing-service � src/Invoice.cs � class Invoice\npublic sealed class Invoice { }", 20, 1, 1, "Invoice")]);

        await consumer.ConsumeAsync(ToOutboxRecord(1, revoked.EventId, RepositoryAclChangedV1.EventTypeName, revoked));
        await consumer.ConsumeAsync(ToOutboxRecord(2, delayedIndexed.EventId, CodeUnitIndexedV1.EventTypeName, delayedIndexed));

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        const string countSql = """
            SELECT count(*) FROM retrieval.chunks
            WHERE source_context = 'code' AND source_entity_id = @codeUnitId AND allowed_principals && @principals;
            """;
        Assert.Equal(0, await conn.ExecuteScalarAsync<long>(countSql, new { codeUnitId, principals = new[] { "group:a" } }));
        Assert.Equal(1, await conn.ExecuteScalarAsync<long>(countSql, new { codeUnitId, principals = new[] { "group:b" } }));

        var stored = await conn.QuerySingleAsync<(long AclVersion, string[] AllowedPrincipals)>(
            "SELECT acl_version, allowed_principals FROM retrieval.code_repository_acls WHERE repository_id = @repositoryId;",
            new { repositoryId });
        Assert.Equal(2, stored.AclVersion);
        Assert.Equal(["group:b"], stored.AllowedPrincipals);

        await using (var scope = _provider.CreateAsyncScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var revokedSearch = await sender.Send(new HybridSearchQuery("Invoice", ["group:a"], IndexProfile: "code"));
            Assert.Empty(revokedSearch.Hits);
        }
    }

    [Fact]
    public async Task EqualVersionAclChange_NeverOverwritesAppliedAcl_AndOverlappingAclUpdatesConflict()
    {
        var consumer = _provider.GetServices<IOutboxConsumer>().OfType<CodeKnowledgeOutboxConsumer>().Single();
        var repositoryId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;

        var restrictive = new RepositoryAclChangedV1(
            Guid.NewGuid(), now, "role:admin", "corr-r", repositoryId, "billing-service", "fp-r", ["group:b"], [], AclVersion: 2);
        var permissive = new RepositoryAclChangedV1(
            Guid.NewGuid(), now.AddSeconds(-5), "role:admin", "corr-p", repositoryId, "billing-service", "fp-p", ["group:a", "group:b"], [], AclVersion: 2);

        await consumer.ConsumeAsync(ToOutboxRecord(1, restrictive.EventId, RepositoryAclChangedV1.EventTypeName, restrictive));
        await consumer.ConsumeAsync(ToOutboxRecord(2, permissive.EventId, RepositoryAclChangedV1.EventTypeName, permissive));

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var stored = await conn.QuerySingleAsync<(long AclVersion, string[] AllowedPrincipals)>(
                "SELECT acl_version, allowed_principals FROM retrieval.code_repository_acls WHERE repository_id = @repositoryId;",
                new { repositoryId });
            Assert.Equal(2, stored.AclVersion);
            Assert.Equal(["group:b"], stored.AllowedPrincipals);
        }

        var repoId = RepoId.New();
        await using (var scope = _provider.CreateAsyncScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            await uow.BeginAsync();
            scope.ServiceProvider.GetRequiredService<IRepositoryStore>().Add(Repository.Create(
                repoId,
                "acl-race-repo",
                RemoteUrl.Parse("https://git.example.com/org/acl-race-repo.git"),
                BranchName.Parse("main"),
                AccessControlList.Create([Principal.Parse("group:a"), Principal.Parse("group:b")]),
                now));
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        await using var first = _provider.CreateAsyncScope();
        await using var second = _provider.CreateAsyncScope();
        var firstRepo = (await first.ServiceProvider.GetRequiredService<IRepositoryStore>().GetByIdAsync(repoId))!;
        var secondRepo = (await second.ServiceProvider.GetRequiredService<IRepositoryStore>().GetByIdAsync(repoId))!;
        Assert.True(firstRepo.UpdateAcl(AccessControlList.Create([Principal.Parse("group:b")]), now.AddMinutes(1)));
        Assert.True(secondRepo.UpdateAcl(AccessControlList.Create([Principal.Parse("group:c")]), now.AddMinutes(1)));
        Assert.Equal(2, firstRepo.AclVersion);
        Assert.Equal(2, secondRepo.AclVersion);

        var firstUow = first.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await firstUow.BeginAsync();
        await firstUow.SaveChangesAsync();
        await firstUow.CommitAsync();

        var secondUow = second.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await secondUow.BeginAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondUow.SaveChangesAsync());
        await secondUow.RollbackAsync();

        await using (var conn = new NpgsqlConnection(_connectionString))
        {
            await conn.OpenAsync();
            var persisted = await conn.QuerySingleAsync<(long AclVersion, string[] AllowedPrincipals)>(
                "SELECT acl_version, allowed_principals FROM software_knowledge.code_repositories WHERE id = @id;",
                new { id = repoId.Value });
            Assert.Equal(2, persisted.AclVersion);
            Assert.Equal(["group:b"], persisted.AllowedPrincipals);
        }
    }

    private static OutboxMessageRecord ToOutboxRecord<TEvent>(long id, Guid eventId, string eventType, TEvent evt) =>
        new(id, eventId, DateTimeOffset.UtcNow, eventType, 1,
            JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)), null, 0);

    private static void CreateSampleBareRepo(string barePath)
    {
        var work = Path.Combine(Path.GetDirectoryName(barePath)!, "seed-work");
        Directory.CreateDirectory(barePath);
        Directory.CreateDirectory(work);

        RunGit(barePath, "init --bare --initial-branch=main");
        RunGit(work, "init --initial-branch=main");
        RunGit(work, "config user.email test@hemou.local");
        RunGit(work, "config user.name Test");

        Directory.CreateDirectory(Path.Combine(work, "src"));
        File.WriteAllText(Path.Combine(work, "src", "ApprovalRequest.cs"), """
            namespace Orders;
            public sealed class ApprovalRequest
            {
                public bool Validate() => true;
            }
            """);

        RunGit(work, "add -A");
        RunGit(work, "commit -m init");
        RunGit(work, $"remote add origin \"{barePath}\"");
        RunGit(work, "push origin main");
    }

    private static void RunGit(string workingDir, string args)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git", args)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {args} failed: {proc.StandardError.ReadToEnd()}");
    }

    private sealed class RecordingModelEmbeddingGenerator(Func<string, int> dimsByModel)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        public ConcurrentQueue<(string ModelId, int Dims)> RecordedCalls { get; } = new();

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var modelId = options?.ModelId ?? "unknown";
            var dims = dimsByModel(modelId);
            RecordedCalls.Enqueue((modelId, dims));

            var embeddings = values.Select(_ =>
            {
                var vec = new float[dims];
                vec[0] = 1.0f;
                return new Embedding<float>(vec);
            }).ToList();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
