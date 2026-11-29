using Dapper;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0014And0015Tests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private string _dbName = null!;
    private string _connectionString = null!;
    private ServiceProvider _provider = null!;

    public async Task InitializeAsync()
    {
        _dbName = $"hemou_m8_mig_{Guid.NewGuid():N}";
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
    public async Task Migration0014_EnforcesUniqueConstraints_LineRangeChecks_SnapshotRetention_AndTrigramIndex()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        var repoId = Guid.NewGuid();
        var commitSha = new string('a', 40);
        var aclHash = new string('b', 64);
        var fileHash = new string('c', 64);

        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_repositories
                (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals)
            VALUES
                (@repoId, 'order-service', 'https://git.example.com/org/order-service.git', 'main', @commitSha, @aclHash, ARRAY['role:dev']);
            """,
            new { repoId, commitSha, aclHash });

        // Unique repo name
        var dupRepoEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO software_knowledge.code_repositories
                    (id, name, remote_url, branch, last_synced_commit_sha, acl_hash, allowed_principals)
                VALUES
                    (@otherId, 'order-service', 'https://git.example.com/org/other.git', 'main', @commitSha, @aclHash, ARRAY['role:dev']);
                """,
                new { otherId = Guid.NewGuid(), commitSha, aclHash }));
        Assert.Equal("23505", dupRepoEx.SqlState);

        var unitId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_units
                (id, repository_id, relative_path, language, file_hash, commit_sha, line_count, allowed_principals)
            VALUES
                (@unitId, @repoId, 'src/Order.cs', 'csharp', @fileHash, @commitSha, 42, ARRAY['role:dev']);
            """,
            new { unitId, repoId, fileHash, commitSha });

        // Unique (repository_id, relative_path)
        var dupUnitEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO software_knowledge.code_units
                    (id, repository_id, relative_path, language, file_hash, commit_sha, line_count, allowed_principals)
                VALUES
                    (@otherId, @repoId, 'src/Order.cs', 'csharp', @fileHash, @commitSha, 10, ARRAY['role:dev']);
                """,
                new { otherId = Guid.NewGuid(), repoId, fileHash, commitSha }));
        Assert.Equal("23505", dupUnitEx.SqlState);

        // LineRange CHECKs: start_line >= 1 and end_line >= start_line
        var badStartEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO software_knowledge.code_symbols
                    (id, code_unit_id, repository_id, kind, fully_qualified_name, signature, doc_comment, start_line, end_line, allowed_principals)
                VALUES
                    (@symId, @unitId, @repoId, 'Method', 'Order.Validate', 'void Validate()', NULL, 0, 5, ARRAY['role:dev']);
                """,
                new { symId = Guid.NewGuid(), unitId, repoId }));
        Assert.Equal("23514", badStartEx.SqlState);

        var badEndEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO software_knowledge.code_symbols
                    (id, code_unit_id, repository_id, kind, fully_qualified_name, signature, doc_comment, start_line, end_line, allowed_principals)
                VALUES
                    (@symId, @unitId, @repoId, 'Method', 'Order.Validate', 'void Validate()', NULL, 10, 5, ARRAY['role:dev']);
                """,
                new { symId = Guid.NewGuid(), unitId, repoId }));
        Assert.Equal("23514", badEndEx.SqlState);

        // Offline snapshot retention when code_unit is deleted
        await conn.ExecuteAsync(
            """
            INSERT INTO software_knowledge.code_snapshots
                (repository_id, commit_sha, relative_path, blob_hash, blob_storage_key, language, line_count)
            VALUES
                (@repoId, @commitSha, 'src/Order.cs', @fileHash, 'snapshots/order-service/src/Order.cs', 'csharp', 42);
            """,
            new { repoId, commitSha, fileHash });

        await conn.ExecuteAsync("DELETE FROM software_knowledge.code_units WHERE id = @unitId;", new { unitId });

        var snapshotCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM software_knowledge.code_snapshots WHERE repository_id = @repoId AND commit_sha = @commitSha;",
            new { repoId, commitSha });
        Assert.Equal(1, snapshotCount);

        // Trigram index exists
        var trgmIndexDef = await conn.ExecuteScalarAsync<string?>(
            """
            SELECT indexdef
            FROM pg_indexes
            WHERE schemaname = 'software_knowledge'
              AND tablename = 'code_symbols'
              AND indexname = 'ix_code_symbols_fqn_trgm';
            """);
        Assert.NotNull(trgmIndexDef);
        Assert.Contains("gin_trgm_ops", trgmIndexDef, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Migration0015_AddsSourceIdentityColumns_CheckConstraint_AndCodeHnswIndex()
    {
        await using var conn = new NpgsqlConnection(_connectionString);
        await conn.OpenAsync();

        // Knowledge row with null document_id is rejected
        var invalidKnowledgeEx = await Assert.ThrowsAsync<PostgresException>(() =>
            conn.ExecuteAsync(
                """
                INSERT INTO retrieval.chunks
                    (id, document_id, source_context, source_entity_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count)
                VALUES
                    (@id, NULL, 'knowledge', @entityId, 0, 'hello', '{}'::jsonb, 'qwen3-embedding:0.6b', ARRAY['role:user'], 'docs', 1);
                """,
                new { id = Guid.NewGuid(), entityId = Guid.NewGuid() }));
        Assert.Equal("23514", invalidKnowledgeEx.SqlState);

        // Code row with null document_id and code_locator succeeds
        var codeUnitId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO retrieval.chunks
                (id, document_id, source_context, source_entity_id, code_locator, ordinal, content, locator, embedding_model, fts_config, allowed_principals, index_profile, token_count)
            VALUES
                (@id, NULL, 'code', @entityId, '{"repo":"order-service","path":"src/Order.cs","commit_sha":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","start_line":1,"end_line":10,"symbol_name":"Order"}'::jsonb, 0, 'public class Order {}', '{}'::jsonb, 'qwen3-embedding:0.6b', 'simple'::regconfig, ARRAY['role:dev'], 'code', 5);
            """,
            new { id = Guid.NewGuid(), entityId = codeUnitId });

        var row = await conn.QuerySingleAsync<(string SourceContext, Guid? SourceEntityId, string? CodeLocator)>(
            "SELECT source_context, source_entity_id, code_locator::text FROM retrieval.chunks WHERE source_entity_id = @entityId;",
            new { entityId = codeUnitId });
        Assert.Equal("code", row.SourceContext);
        Assert.Equal(codeUnitId, row.SourceEntityId);
        Assert.NotNull(row.CodeLocator);
        Assert.Contains("order-service", row.CodeLocator, StringComparison.Ordinal);

        var codeHnswIndex = await conn.ExecuteScalarAsync<string?>(
            """
            SELECT indexdef
            FROM pg_indexes
            WHERE schemaname = 'retrieval'
              AND tablename = 'chunks'
              AND indexname = 'ix_retrieval_chunks_code_hnsw';
            """);
        Assert.NotNull(codeHnswIndex);
        Assert.Contains("hnsw", codeHnswIndex, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("code", codeHnswIndex, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("768", codeHnswIndex, StringComparison.OrdinalIgnoreCase);
    }
}
