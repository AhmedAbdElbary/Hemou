using System.Diagnostics;
using System.Text.Json;
using Dapper;
using Hemou.Application;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.SoftwareKnowledge;
using Hemou.Application.SoftwareKnowledge.Contracts;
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
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class ApiContractRetrievalIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const int ApiSpecsDims = 768;

    private const string OpenApiSpec = """
        openapi: 3.0.3
        info: { title: Orders, version: '1.0.0' }
        security:
          - bearer: []
        components:
          securitySchemes:
            bearer: { type: http, scheme: bearer }
        paths:
          /api/v1/orders/{id}:
            get:
              operationId: getOrder
              summary: Get order by id
              parameters:
                - { name: id, in: path, required: true, schema: { type: string } }
              responses:
                '200':
                  description: ok
                  content:
                    application/json:
                      schema:
                        $ref: 'schemas/order.yaml#/Order'
        """;

    private const string AsyncApiSpec = """
        asyncapi: 3.0.0
        info:
          title: Order events
          version: 1.0.0
        channels:
          orderCreated:
            address: order.created
            messages:
              OrderCreated:
                payload:
                  type: object
                  properties:
                    orderId: { type: string }
        operations:
          publishOrderCreated:
            action: send
            channel:
              $ref: '#/channels/orderCreated'
            summary: Publish order created
        """;

    private const string ProtoSpec = """
        syntax = "proto3";
        package shop.billing;

        service BillingService {
          rpc Charge (ChargeRequest) returns (ChargeReply);
        }

        message ChargeRequest {
          string order_id = 1;
          int64 amount_cents = 2;
        }

        message ChargeReply {
          bool accepted = 1;
        }
        """;

    private string _dbName = null!;
    private string _connectionString = null!;
    private string _tempRoot = null!;
    private string _workRepo = null!;
    private string _bareRepo = null!;
    private IConfigurationRoot _config = null!;
    private ServiceProvider _provider = null!;
    private readonly CountingEmbeddingService _embeddings = new(ApiSpecsDims);
    private long _lastConsumedOutboxId;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m9_retr_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{_dbName}\";");
        }

        _connectionString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = _dbName }.ConnectionString;

        _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou_m9_retr_{Guid.NewGuid():N}");
        _workRepo = Path.Combine(_tempRoot, "work");
        _bareRepo = Path.Combine(_tempRoot, "remote.git");
        Directory.CreateDirectory(Path.Combine(_workRepo, "schemas"));

        RunGit(_workRepo, "init", "-b", "main");
        RunGit(_workRepo, "config", "user.email", "test@hemou.local");
        RunGit(_workRepo, "config", "user.name", "Hemou Test");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "openapi.yaml"), OpenApiSpec);
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "schemas", "order.yaml"), "Order:\n  type: object\n  properties:\n    id: { type: string }\n");
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "events.yaml"), AsyncApiSpec);
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "billing.proto"), ProtoSpec);
        RunGit(_workRepo, "add", "-A");
        RunGit(_workRepo, "commit", "-m", "initial contracts");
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
                ["Hemou:Knowledge:IndexProfiles:api_specs:EmbeddingModel"] = "nomic-embed-text",
                ["Hemou:Knowledge:IndexProfiles:api_specs:EmbeddingDimensions"] = ApiSpecsDims.ToString(),
                ["Hemou:Knowledge:IndexProfiles:api_specs:FullTextConfig"] = "simple",
                ["Hemou:Knowledge:IndexProfiles:api_specs:Chunking:TargetTokens"] = "300",
                ["Hemou:Knowledge:IndexProfiles:api_specs:Chunking:MaxTokens"] = "512",
                ["Hemou:Knowledge:IndexProfiles:api_specs:Chunking:OverlapTokens"] = "0",
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16",
                ["Hemou:CodeKnowledge:WorkspaceRoot"] = Path.Combine(_tempRoot, "ws"),
                ["Hemou:CodeKnowledge:SnapshotRoot"] = Path.Combine(_tempRoot, "snaps"),
                ["Hemou:CodeKnowledge:Repositories:0:Name"] = "order-service",
                ["Hemou:CodeKnowledge:Repositories:0:RemoteUrl"] = new Uri(_bareRepo).AbsoluteUri,
                ["Hemou:CodeKnowledge:Repositories:0:Branch"] = "main",
                ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0"] = "role:dev",
                ["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:1"] = "user:revoked"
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
        services.AddHemouKnowledgeChunking(_config);
        services.AddHemouRetrieval(_config);
        services.AddHemouSoftwareKnowledge(_config);
        services.AddSingleton<IBatchEmbeddingService>(_embeddings);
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
    public async Task Contracts_AreProjectedIntoApiSpecsChunks_AndFollowAclDependencyAndDeletionChanges()
    {
        await SyncAsync();
        var indexed = await ConsumePendingAsync();
        Assert.Equal(3, indexed.Length);

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var openApiId = await conn.ExecuteScalarAsync<Guid>(
            "SELECT id FROM software_knowledge.api_contracts WHERE relative_path = 'openapi.yaml';");

        // One chunk per operation/message with the contract ACL copied onto every chunk.
        var chunks = (await conn.QueryAsync<(Guid SourceEntityId, string[] Principals, string Locator, string Fts)>(
            """
            SELECT source_entity_id, allowed_principals, api_locator::text, fts_config::text
            FROM retrieval.chunks WHERE index_profile = 'api_specs';
            """)).ToArray();
        Assert.Equal(await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM software_knowledge.api_operations;"), chunks.Length);
        Assert.All(chunks, c => Assert.Equal(["role:dev", "user:revoked"], c.Principals.Order()));
        Assert.All(chunks, c => Assert.Equal("simple", c.Fts));
        using (var locator = JsonDocument.Parse(chunks.Single(c => c.SourceEntityId == openApiId).Locator))
        {
            Assert.Equal(openApiId, locator.RootElement.GetProperty("contractId").GetGuid());
            Assert.Equal("openapi.yaml", locator.RootElement.GetProperty("relativePath").GetString());
            Assert.Equal("getOrder", locator.RootElement.GetProperty("operationIdentifier").GetString());
            Assert.Equal("HttpEndpoint", locator.RootElement.GetProperty("kind").GetString());
            Assert.Equal("GET", locator.RootElement.GetProperty("method").GetString(), ignoreCase: true);
            Assert.Equal("/api/v1/orders/{id}", locator.RootElement.GetProperty("pathOrTopic").GetString());
            Assert.Matches("^[0-9a-f]{40}$", locator.RootElement.GetProperty("commitSha").GetString()!);
        }

        // The simple FTS config keeps route templates, topics and proto names searchable as written.
        foreach (var term in new[] { "/api/v1/orders/{id}", "order.created", "ChargeRequest" })
        {
            Assert.True(
                await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM retrieval.chunks WHERE index_profile = 'api_specs' AND tsv @@ websearch_to_tsquery('simple', @term);",
                    new { term }) > 0,
                $"Expected FTS match for '{term}'.");
        }

        Assert.NotEmpty((await SearchAsync("/api/v1/orders/{id}", "role:dev")).Hits);
        Assert.Contains((await SearchAsync("order.created", "user:revoked")).Hits, h => h.Content.Contains("order.created"));
        Assert.Empty((await SearchAsync("ChargeRequest", "role:other")).Hits);

        // Outbox replay is idempotent: the dedupe ledger skips the already-consumed event.
        var chunkIdsBefore = await ChunkIdsAsync(conn);
        _embeddings.Reset();
        var consumer = GetConsumer();
        foreach (var message in indexed)
            await consumer.ConsumeAsync(message);
        Assert.Equal(0, _embeddings.CallCount);
        Assert.Equal(chunkIdsBefore, await ChunkIdsAsync(conn));

        // ACL-only revocation updates chunks and catalog without re-embedding.
        var embeddingBefore = await conn.ExecuteScalarAsync<string>(
            "SELECT embedding::text FROM retrieval.chunks WHERE source_entity_id = @openApiId;", new { openApiId });
        _config["Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:1"] = null;
        _config.Reload();
        await SyncAsync();
        var aclMessages = await ConsumePendingAsync();
        Assert.Contains(aclMessages, m => m.EventType == ApiContractAclChangedV1.EventTypeName);
        Assert.DoesNotContain(aclMessages, m => m.EventType == ApiContractIndexedV1.EventTypeName);
        Assert.Equal(0, _embeddings.CallCount);
        Assert.Equal(chunkIdsBefore, await ChunkIdsAsync(conn));
        Assert.Equal(embeddingBefore, await conn.ExecuteScalarAsync<string>(
            "SELECT embedding::text FROM retrieval.chunks WHERE source_entity_id = @openApiId;", new { openApiId }));
        Assert.Empty((await SearchAsync("order.created", "user:revoked")).Hits);
        Assert.NotEmpty((await SearchAsync("order.created", "role:dev")).Hits);
        Assert.Empty((await ListContractsAsync("user:revoked")).Items);
        Assert.Equal(3, (await ListContractsAsync("role:dev")).TotalCount);

        // A change to a referenced schema file only (dependency fingerprint) re-indexes the OpenAPI contract.
        await File.WriteAllTextAsync(Path.Combine(_workRepo, "schemas", "order.yaml"), "Order:\n  type: object\n  properties:\n    id: { type: string }\n    grandTotal: { type: number }\n");
        CommitAndPush("change referenced schema");
        await SyncAsync();
        var reindexed = await ConsumePendingAsync();
        Assert.Single(reindexed, m => m.EventType == ApiContractIndexedV1.EventTypeName);
        Assert.Equal(1, _embeddings.CallCount);
        Assert.Contains("grandTotal", await conn.ExecuteScalarAsync<string>(
            "SELECT content FROM retrieval.chunks WHERE source_entity_id = @openApiId;", new { openApiId }));

        // Deleting the contract file removes its chunks.
        File.Delete(Path.Combine(_workRepo, "openapi.yaml"));
        CommitAndPush("remove openapi contract");
        await SyncAsync();
        await ConsumePendingAsync();
        Assert.Equal(0, await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM retrieval.chunks WHERE source_entity_id = @openApiId;", new { openApiId }));
        Assert.True(await conn.ExecuteScalarAsync<bool>(
            "SELECT is_deleted FROM retrieval.api_contract_acls WHERE api_contract_id = @openApiId;", new { openApiId }));
        Assert.True(await conn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM retrieval.chunks WHERE index_profile = 'api_specs';") > 0);
    }

    [Fact]
    public async Task StaleOrEqualAclVersionEvents_NeverOverwriteNewerContractAcl()
    {
        var contractId = Guid.NewGuid();
        var consumer = GetConsumer();
        var outboxId = 0L;

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, IndexedEvent(contractId, 2, ["group:new"])));
        Assert.Equal(["group:new"], await ChunkPrincipalsAsync(contractId));

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractAclChangedV1.EventTypeName,
            new ApiContractAclChangedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", null, "order-service", [contractId], ["group:old"], 1)));
        Assert.Equal(["group:new"], await ChunkPrincipalsAsync(contractId));

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractAclChangedV1.EventTypeName,
            new ApiContractAclChangedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", null, "order-service", [contractId], ["group:same"], 2)));
        Assert.Equal(["group:new"], await ChunkPrincipalsAsync(contractId));

        // A delayed index event rebuilds content but keeps the newest stored ACL.
        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, IndexedEvent(contractId, 1, ["group:old"])));
        Assert.Equal(["group:new"], await ChunkPrincipalsAsync(contractId));

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractAclChangedV1.EventTypeName,
            new ApiContractAclChangedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", null, "order-service", [contractId], ["group:newest"], 3)));
        Assert.Equal(["group:newest"], await ChunkPrincipalsAsync(contractId));
    }

    [Fact]
    public async Task DelayedIndexAfterRevokeAndRemove_NeverResurrectsContract_UntilStrictlyNewerAclVersion()
    {
        var contractId = Guid.NewGuid();
        var revoked = $"user:revoked-{contractId:N}";
        var dev = $"role:dev-{contractId:N}";
        var consumer = GetConsumer();
        var outboxId = 0L;
        var delayedIndex = IndexedEvent(contractId, 1, [dev, revoked]);

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, IndexedEvent(contractId, 1, [dev, revoked])));
        Assert.NotEmpty((await SearchAsync("getOrder", revoked)).Hits);

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractAclChangedV1.EventTypeName,
            new ApiContractAclChangedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", null, "order-service", [contractId], [dev], 2)));
        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractRemovedV1.EventTypeName,
            new ApiContractRemovedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", contractId, null, "order-service", "openapi.yaml", 2)));

        // The failed v1 index event is retried after revocation and removal.
        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, delayedIndex));
        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractAclChangedV1.EventTypeName,
            new ApiContractAclChangedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", null, "order-service", [contractId], [dev, revoked], 1)));

        Assert.Equal(0, await ContractChunkCountAsync(contractId));
        Assert.Empty((await SearchAsync("getOrder", revoked)).Hits);
        Assert.Empty((await SearchAsync("getOrder", dev)).Hits);

        // An equal ACL version cannot lift the tombstone either; only a strictly newer one re-creates content.
        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, IndexedEvent(contractId, 2, [dev])));
        Assert.Equal(0, await ContractChunkCountAsync(contractId));

        await consumer.ConsumeAsync(ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, IndexedEvent(contractId, 3, [dev])));
        Assert.Equal([dev], await ChunkPrincipalsAsync(contractId));
        Assert.Empty((await SearchAsync("getOrder", revoked)).Hits);
        Assert.NotEmpty((await SearchAsync("getOrder", dev)).Hits);
    }

    [Fact]
    public async Task ConcurrentIndexAndRemove_LeaveNoSurvivingChunks_AndDurableTombstone()
    {
        var consumer = GetConsumer();
        var outboxId = 0L;

        for (var iteration = 0; iteration < 25; iteration++)
        {
            var contractId = Guid.NewGuid();
            var indexed = ToOutboxRecord(++outboxId, ApiContractIndexedV1.EventTypeName, IndexedEvent(contractId, 1, ["role:dev"]));
            var removed = ToOutboxRecord(++outboxId, ApiContractRemovedV1.EventTypeName,
                new ApiContractRemovedV1(Guid.NewGuid(), DateTimeOffset.UtcNow, "system", "corr", contractId, null, "order-service", "openapi.yaml", 2));

            await Task.WhenAll(
                Task.Run(() => consumer.ConsumeAsync(indexed)),
                Task.Run(() => consumer.ConsumeAsync(removed)));

            Assert.Equal(0, await ContractChunkCountAsync(contractId));
            await using var conn = new NpgsqlConnection(_connectionString);
            await conn.OpenAsync();
            var (isDeleted, aclVersion) = await conn.QuerySingleAsync<(bool, long)>(
                "SELECT is_deleted, acl_version FROM retrieval.api_contract_acls WHERE api_contract_id = @contractId;",
                new { contractId });
            Assert.True(isDeleted);
            Assert.Equal(2, aclVersion);
        }
    }

    [Fact]
    public async Task DenseOperationPayload_IsCappedByCanonicalTokenCounter()
    {
        var contractId = Guid.NewGuid();
        var dense = string.Concat(Enumerable.Range(0, 200).Select(i => $"f{i:D4}:int,"));
        var evt = IndexedEvent(contractId, 1, ["role:dev"]) with
        {
            Operations = [new ApiOperationPayloadV1("getOrder", "HttpEndpoint", "GET", "/api/v1/orders/{id}", "Get order", dense, null, """{"kind":"unknown"}""")]
        };
        Assert.True(dense.Length >= 2000);

        await GetConsumer().ConsumeAsync(ToOutboxRecord(1, ApiContractIndexedV1.EventTypeName, evt));

        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var (content, tokenCount) = await conn.QuerySingleAsync<(string, int)>(
            "SELECT content, token_count FROM retrieval.chunks WHERE source_entity_id = @contractId;", new { contractId });
        var tokenCounter = _provider.GetRequiredService<ITextTokenCounter>();
        Assert.True(tokenCounter.CountTokens(content) <= 512, $"Chunk has {tokenCounter.CountTokens(content)} tokens.");
        Assert.Equal(tokenCounter.CountTokens(content), tokenCount);
        Assert.True(tokenCounter.CountTokens(content + "xxxx") > 512);
    }

    private async Task<int> ContractChunkCountAsync(Guid contractId)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        return await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM retrieval.chunks WHERE source_entity_id = @contractId;", new { contractId });
    }
    private static ApiContractIndexedV1 IndexedEvent(Guid contractId, long aclVersion, IReadOnlyList<string> principals) =>
        new(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "system",
            "corr",
            contractId,
            null,
            "order-service",
            "openapi.yaml",
            new string('a', 40),
            "OpenApi",
            "3.0.3",
            "1.0.0",
            "Orders",
            new string('b', 64),
            new string('c', 64),
            "[]",
            principals,
            aclVersion,
            [new ApiOperationPayloadV1("getOrder", "HttpEndpoint", "GET", "/api/v1/orders/{id}", "Get order", null, null, """{"kind":"unknown"}""")]);

    private static OutboxMessageRecord ToOutboxRecord<TEvent>(long id, string eventType, TEvent evt) =>
        new(id, Guid.NewGuid(), DateTimeOffset.UtcNow, eventType, 1,
            JsonSerializer.Serialize(evt, new JsonSerializerOptions(JsonSerializerDefaults.Web)), null, 0);

    private static async Task<Guid[]> ChunkIdsAsync(NpgsqlConnection conn) =>
        (await conn.QueryAsync<Guid>("SELECT id FROM retrieval.chunks WHERE index_profile = 'api_specs' ORDER BY id;")).ToArray();

    private ApiContractsOutboxConsumer GetConsumer() =>
        _provider.GetServices<IOutboxConsumer>().OfType<ApiContractsOutboxConsumer>().Single();

    private async Task<string[]> ChunkPrincipalsAsync(Guid contractId)
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        return await conn.QuerySingleAsync<string[]>(
            "SELECT allowed_principals FROM retrieval.chunks WHERE source_entity_id = @contractId;", new { contractId });
    }

    private async Task<OutboxMessageRecord[]> ConsumePendingAsync()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();
        var messages = (await conn.QueryAsync<OutboxMessageRecord>(
            """
            SELECT id AS Id, event_id AS EventId, event_type AS EventType, schema_version AS SchemaVersion,
                   occurred_at AS OccurredAtUtc, correlation_id AS CorrelationId,
                   attempt_count AS AttemptCount, payload_json::text AS PayloadJson
            FROM hemou_meta.outbox_messages
            WHERE event_type LIKE 'software_knowledge.api_contract%' AND id > @lastId
            ORDER BY id ASC;
            """,
            new { lastId = _lastConsumedOutboxId })).ToArray();

        _embeddings.Reset();
        var consumer = GetConsumer();
        foreach (var message in messages)
        {
            await consumer.ConsumeAsync(message);
            _lastConsumedOutboxId = message.Id;
        }

        return messages;
    }

    private async Task<HybridSearchResult> SearchAsync(string query, string principal)
    {
        await using var scope = _provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new HybridSearchQuery(query, [principal], IndexProfile: "api_specs"));
    }

    private async Task<ApiContractPageDto> ListContractsAsync(string principal)
    {
        await using var scope = _provider.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<ISender>()
            .Send(new ListApiContractsQuery(1, 20, null, null, null, [principal]));
        Assert.True(result.IsSuccess);
        return result.Value;
    }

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

    private sealed class CountingEmbeddingService(int dimensions) : IBatchEmbeddingService
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        public void Reset() => Interlocked.Exchange(ref _callCount, 0);

        public Task<EmbeddingBatchResult> EmbedAsync(
            IReadOnlyList<string> texts,
            string profileName,
            CancellationToken cancellationToken = default)
        {
            if (texts.Any(t => t.Contains("Operation: ", StringComparison.Ordinal)))
                Interlocked.Increment(ref _callCount);

            var vectors = texts.Select(text =>
            {
                var vector = Enumerable.Repeat(0.01f, dimensions).ToArray();
                vector[(int)((uint)StringComparer.Ordinal.GetHashCode(text) % (uint)dimensions)] = 1f;
                return vector;
            }).ToArray();

            return Task.FromResult(new EmbeddingBatchResult(vectors, 1));
        }
    }
}
