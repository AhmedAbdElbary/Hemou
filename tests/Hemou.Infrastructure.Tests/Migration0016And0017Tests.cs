using Dapper;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0016And0017Tests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private const string CommitSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly string Hash = new('c', 64);

    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m9_mig_{Guid.NewGuid():N}";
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
    public async Task Migration0016_EnforcesKindChecks_Uniqueness_UnknownAuthDefault_AndCascades()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var repoId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_repositories
                (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals)
            VALUES (@repoId, 'order-service', 'https://git.example.com/org/order-service.git', 'main', @CommitSha, @Hash, ARRAY['role:dev']);
            """,
            new { repoId, CommitSha, Hash });

        var contractId = Guid.NewGuid();
        await InsertContractAsync(conn, contractId, repoId, "api/openapi.yaml", "OpenApi");

        var dupContract = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertContractAsync(conn, Guid.NewGuid(), repoId, "api/openapi.yaml", "OpenApi"));
        Assert.Equal("23505", dupContract.SqlState);

        var badKind = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertContractAsync(conn, Guid.NewGuid(), repoId, "api/other.yaml", "Graphql"));
        Assert.Equal("23514", badKind.SqlState);

        var badRepo = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertContractAsync(conn, Guid.NewGuid(), Guid.NewGuid(), "api/x.yaml", "OpenApi"));
        Assert.Equal("23503", badRepo.SqlState);

        await InsertContractAsync(conn, Guid.NewGuid(), null, "standalone/a.proto", "Protobuf");
        var dupStandalone = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertContractAsync(conn, Guid.NewGuid(), null, "standalone/a.proto", "Protobuf"));
        Assert.Equal("23505", dupStandalone.SqlState);

        await InsertOperationAsync(conn, contractId, "listPets", "HttpEndpoint");

        var dupOperation = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertOperationAsync(conn, contractId, "listPets", "HttpEndpoint"));
        Assert.Equal("23505", dupOperation.SqlState);

        var badOperationKind = await Assert.ThrowsAsync<PostgresException>(() =>
            InsertOperationAsync(conn, contractId, "other", "Webhook"));
        Assert.Equal("23514", badOperationKind.SqlState);

        var auth = await conn.ExecuteScalarAsync<string>(
            "SELECT effective_auth_requirements_json->>'kind' FROM software_knowledge.api_operations WHERE api_contract_id = @contractId;",
            new { contractId });
        Assert.Equal("unknown", auth);

        await conn.ExecuteAsync("DELETE FROM software_knowledge.api_contracts WHERE id = @contractId;", new { contractId });
        var remainingOps = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.api_operations WHERE api_contract_id = @contractId;",
            new { contractId });
        Assert.Equal(0, remainingOps);

        var otherContract = Guid.NewGuid();
        await InsertContractAsync(conn, otherContract, repoId, "api/events.yaml", "AsyncApi");
        await conn.ExecuteAsync("DELETE FROM software_knowledge.code_repositories WHERE id = @repoId;", new { repoId });
        var remainingContracts = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.api_contracts WHERE repository_id = @repoId;",
            new { repoId });
        Assert.Equal(0, remainingContracts);

        var indexes = (await conn.QueryAsync<string>(
            "SELECT indexname FROM pg_indexes WHERE schemaname = 'software_knowledge' AND tablename IN ('api_contracts', 'api_operations');"))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("ix_api_contracts_allowed_principals_gin", indexes);
        Assert.Contains("ix_api_operations_allowed_principals_gin", indexes);
        Assert.Contains("uq_api_contracts_repository_path", indexes);
        Assert.Contains("uq_api_operations_contract_identifier", indexes);
    }

    [Fact]
    public async Task Migration0017_AddsApiLocator_AndApiSpecsHnswIndex()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var entityId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO retrieval.chunks
                (id, document_id, source_context, source_entity_id, api_locator, ordinal, content, locator, embedding_model, fts_config, allowed_principals, index_profile, token_count)
            VALUES
                (@id, NULL, 'api_contract', @entityId, '{"contract_id":"c1","operation":"GET /pets"}'::jsonb, 0, 'GET /pets', '{}'::jsonb, 'nomic-embed-text', 'simple'::regconfig, ARRAY['role:dev'], 'api_specs', 3);
            """,
            new { id = Guid.NewGuid(), entityId });

        var locator = await conn.ExecuteScalarAsync<string>(
            "SELECT api_locator->>'operation' FROM retrieval.chunks WHERE source_entity_id = @entityId;",
            new { entityId });
        Assert.Equal("GET /pets", locator);

        var hnsw = await conn.ExecuteScalarAsync<string?>(
            """
            SELECT indexdef FROM pg_indexes
            WHERE schemaname = 'retrieval' AND tablename = 'chunks' AND indexname = 'ix_retrieval_chunks_api_specs_hnsw';
            """);
        Assert.NotNull(hnsw);
        Assert.Contains("hnsw", hnsw, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("api_specs", hnsw, StringComparison.Ordinal);
        Assert.Contains("768", hnsw, StringComparison.Ordinal);

        var guardTable = await conn.ExecuteScalarAsync<string?>(
            "SELECT to_regclass('retrieval.api_contract_acls')::text;");
        Assert.Equal("retrieval.api_contract_acls", guardTable);

        var tombstoneColumn = await conn.QuerySingleAsync<(string DataType, string IsNullable, string? DefaultValue)>(
            """
            SELECT data_type, is_nullable, column_default
            FROM information_schema.columns
            WHERE table_schema = 'retrieval' AND table_name = 'api_contract_acls' AND column_name = 'is_deleted';
            """);
        Assert.Equal("boolean", tombstoneColumn.DataType);
        Assert.Equal("NO", tombstoneColumn.IsNullable);
        Assert.Equal("false", tombstoneColumn.DefaultValue);
    }

    private static Task InsertContractAsync(NpgsqlConnection conn, Guid id, Guid? repoId, string path, string kind) =>
        conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.api_contracts
                (id, repository_id, source_name, relative_path, contract_kind, spec_version, commit_sha, file_hash, dependency_fingerprint, allowed_principals)
            VALUES (@id, @repoId, 'order-service', @path, @kind, '3.1.0', @CommitSha, @Hash, @Hash, ARRAY['role:dev']);
            """,
            new { id, repoId, path, kind, CommitSha, Hash });

    private static Task InsertOperationAsync(NpgsqlConnection conn, Guid contractId, string identifier, string kind) =>
        conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.api_operations
                (id, api_contract_id, operation_kind, identifier, allowed_principals)
            VALUES (@id, @contractId, @kind, @identifier, ARRAY['role:dev']);
            """,
            new { id = Guid.NewGuid(), contractId, kind, identifier });
}
