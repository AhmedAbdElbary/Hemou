using Dapper;
using Hemou.Application.Common;
using Hemou.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Pgvector;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class PersistenceFoundationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHemouPersistence(config);
        _provider = services.BuildServiceProvider();

        _provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
    }

    [Fact]
    public void Migrations_RunTwice_AreIdempotent()
    {
        var runner = _provider.GetRequiredService<DbMigrationRunner>();
        var ex = Record.Exception(() => runner.RunMigrations());
        Assert.Null(ex);
    }

    [Fact]
    public async Task EfCoreModel_AlignsWithDbUpSchemaInInformationSchema()
    {
        using var scope = _provider.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();
        var connectionFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        foreach (var entityType in dbContext.Model.GetEntityTypes())
        {
            var schema = entityType.GetSchema() ?? "public";
            var tableName = entityType.GetTableName()!;

            var columns = (await conn.QueryAsync<string>(
                """
                SELECT column_name
                FROM information_schema.columns
                WHERE table_schema = @schema AND table_name = @tableName
                """,
                new { schema, tableName })).ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.NotEmpty(columns);

            foreach (var property in entityType.GetProperties())
            {
                var columnName = property.GetColumnName();
                Assert.Contains(columnName, columns);
            }
        }
    }

    [Fact]
    public async Task GinIndexes_ExistOnDocumentsMetadata_AndChunksTsvAndAllowedPrincipals()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var indexes = (await conn.QueryAsync<(string SchemaName, string TableName, string IndexName, string IndexDef)>(
            """
            SELECT schemaname, tablename, indexname, indexdef
            FROM pg_indexes
            WHERE schemaname IN ('knowledge', 'retrieval')
            """)).ToList();

        Assert.Contains(indexes, i =>
            i.SchemaName == "knowledge" && i.TableName == "documents" &&
            i.IndexDef.Contains("USING gin (metadata)", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(indexes, i =>
            i.SchemaName == "retrieval" && i.TableName == "chunks" &&
            i.IndexDef.Contains("USING gin (tsv)", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(indexes, i =>
            i.SchemaName == "retrieval" && i.TableName == "chunks" &&
            i.IndexDef.Contains("USING gin (allowed_principals)", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task NoHnswOrIvfFlatIndex_ExistsAnywhereInDatabase()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var annIndexes = (await conn.QueryAsync<string>(
            """
            SELECT indexdef
            FROM pg_indexes
            WHERE indexdef ~* '\mUSING\s+(hnsw|ivfflat)\M'
            """)).ToList();

        Assert.Empty(annIndexes);
    }

    [Fact]
    public async Task ChunksDefaults_DocumentTypeGenericAndIsCurrentRevisionTrue_AppliedWhenOmitted()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var chunkId = Guid.NewGuid();
        var docId = Guid.NewGuid();

        await conn.ExecuteAsync(
            """
            INSERT INTO retrieval.chunks
                (id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count)
            VALUES
                (@chunkId, @docId, 0, 'hello world', '{"page":1}'::jsonb, 'qwen3-embedding:0.6b', ARRAY['role:engineer'], 'docs', 2);
            """,
            new { chunkId, docId });

        var row = await conn.QuerySingleAsync<(string DocumentType, bool IsCurrentRevision)>(
            "SELECT document_type, is_current_revision FROM retrieval.chunks WHERE id = @chunkId",
            new { chunkId });

        Assert.Equal("Generic", row.DocumentType);
        Assert.True(row.IsCurrentRevision);
    }

    [Fact]
    public async Task ChunksEmbeddingColumn_HasNoFixedDimension_AndAcceptsDifferentVectorLengths()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var atttypmod = await conn.ExecuteScalarAsync<int>(
            """
            SELECT a.atttypmod
            FROM pg_attribute a
            JOIN pg_class c ON a.attrelid = c.oid
            JOIN pg_namespace n ON c.relnamespace = n.oid
            WHERE n.nspname = 'retrieval' AND c.relname = 'chunks' AND a.attname = 'embedding';
            """);

        Assert.Equal(-1, atttypmod);

        var docId = Guid.NewGuid();
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO retrieval.chunks
                (id, document_id, ordinal, content, locator, embedding, embedding_model, allowed_principals, index_profile, token_count)
            VALUES
                (@id1, @docId, 0, 'three dims', '{}'::jsonb, @v3, 'm1', ARRAY['role:engineer'], 'docs', 2),
                (@id2, @docId, 1, 'five dims', '{}'::jsonb, @v5, 'm2', ARRAY['role:engineer'], 'code', 2);
            """,
            (NpgsqlConnection)conn);
        cmd.Parameters.AddWithValue("id1", Guid.NewGuid());
        cmd.Parameters.AddWithValue("id2", Guid.NewGuid());
        cmd.Parameters.AddWithValue("docId", docId);
        cmd.Parameters.AddWithValue("v3", new Vector(new float[] { 1f, 2f, 3f }));
        cmd.Parameters.AddWithValue("v5", new Vector(new float[] { 1f, 2f, 3f, 4f, 5f }));
        await cmd.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task UniqueConstraints_EnforcedOnDocumentsSourceExternalId_AndChunksDocumentOrdinal()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var blobHash = new string('a', 64);
        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.blobs (hash, size_bytes, mime_type, reference_count)
            VALUES (@blobHash, 10, 'text/plain', 1)
            ON CONFLICT (hash) DO NOTHING;
            """,
            new { blobHash });

        var source = $"src-{Guid.NewGuid():N}";
        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.documents
                (id, source, external_id, title, file_name, extension, declared_mime_type, detected_mime_type,
                 size_bytes, blob_hash, content_hash, level, status, allowed_principals)
            VALUES
                (@id, @source, 'ext-1', 'T', 'f.txt', '.txt', 'text/plain', 'text/plain',
                 10, @blobHash, @blobHash, 'L0', 'Stored', ARRAY['role:engineer']);
            """,
            new { id = Guid.NewGuid(), source, blobHash });

        var dupDocEx = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(
            """
            INSERT INTO knowledge.documents
                (id, source, external_id, title, file_name, extension, declared_mime_type, detected_mime_type,
                 size_bytes, blob_hash, content_hash, level, status, allowed_principals)
            VALUES
                (@id, @source, 'ext-1', 'T2', 'f2.txt', '.txt', 'text/plain', 'text/plain',
                 10, @blobHash, @blobHash, 'L0', 'Stored', ARRAY['role:engineer']);
            """,
            new { id = Guid.NewGuid(), source, blobHash }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, dupDocEx.SqlState);

        var docId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO retrieval.chunks
                (id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count)
            VALUES
                (@id, @docId, 0, 'c1', '{}'::jsonb, 'm1', ARRAY['role:engineer'], 'docs', 1);
            """,
            new { id = Guid.NewGuid(), docId });

        var dupChunkEx = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(
            """
            INSERT INTO retrieval.chunks
                (id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count)
            VALUES
                (@id, @docId, 0, 'c2', '{}'::jsonb, 'm1', ARRAY['role:engineer'], 'docs', 1);
            """,
            new { id = Guid.NewGuid(), docId }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, dupChunkEx.SqlState);
    }

    [Fact]
    public async Task DocumentsAclCheck_RejectsEmptyArray()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var blobHash = new string('b', 64);
        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.blobs (hash, size_bytes, mime_type, reference_count)
            VALUES (@blobHash, 10, 'text/plain', 1)
            ON CONFLICT (hash) DO NOTHING;
            """,
            new { blobHash });

        var ex = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(
            """
            INSERT INTO knowledge.documents
                (id, source, external_id, title, file_name, extension, declared_mime_type, detected_mime_type,
                 size_bytes, blob_hash, content_hash, level, status, allowed_principals)
            VALUES
                (@id, @source, 'ext-empty-acl', 'T', 'f.txt', '.txt', 'text/plain', 'text/plain',
                 10, @blobHash, @blobHash, 'L0', 'Stored', ARRAY[]::text[]);
            """,
            new { id = Guid.NewGuid(), source = $"src-{Guid.NewGuid():N}", blobHash }));

        Assert.Equal(PostgresErrorCodes.CheckViolation, ex.SqlState);
    }

    [Fact]
    public async Task IngestionJobsPartialUniqueIndex_RejectsSecondActiveJob_AllowsAfterCompleted()
    {
        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connectionFactory.OpenConnectionAsync();

        var source = $"src-{Guid.NewGuid():N}";
        var firstId = Guid.NewGuid();
        var thirdId = Guid.NewGuid();
        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.ingestion_jobs (id, source, kind, status)
            VALUES (@firstId, @source, 'FullSync', 'Queued');
            """,
            new { firstId, source });

        var conflictEx = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(
            """
            INSERT INTO knowledge.ingestion_jobs (id, source, kind, status)
            VALUES (@secondId, @source, 'FullSync', 'Running');
            """,
            new { secondId = Guid.NewGuid(), source }));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, conflictEx.SqlState);

        await conn.ExecuteAsync(
            "UPDATE knowledge.ingestion_jobs SET status = 'Completed' WHERE id = @firstId;",
            new { firstId });

        await conn.ExecuteAsync(
            """
            INSERT INTO knowledge.ingestion_jobs (id, source, kind, status)
            VALUES (@thirdId, @source, 'FullSync', 'Queued');
            """,
            new { thirdId, source });

        await conn.ExecuteAsync(
            "DELETE FROM knowledge.ingestion_jobs WHERE id IN (@firstId, @thirdId);",
            new { firstId, thirdId });
    }

    [Fact]
    public async Task UnitOfWork_SharedTransaction_RollsBackOnRollback_AndCommitsTogether()
    {
        var rollbackBlobHash = new string('c', 64);
        var commitBlobHash = new string('d', 64);
        var commitChunkId = Guid.NewGuid();
        var commitDocId = Guid.NewGuid();

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var dbSession = scope.ServiceProvider.GetRequiredService<IDbSession>();
            var dbContext = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();

            await uow.BeginAsync();
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO knowledge.blobs (hash, size_bytes, mime_type, reference_count) VALUES ({rollbackBlobHash}, 5, 'text/plain', 1);");
            await dbSession.Connection!.ExecuteAsync(
                """
                INSERT INTO retrieval.chunks
                    (id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count)
                VALUES
                    (@id, @docId, 0, 'rolled back', '{}'::jsonb, 'm1', ARRAY['role:engineer'], 'docs', 2);
                """,
                new { id = Guid.NewGuid(), docId = Guid.NewGuid() },
                transaction: dbSession.Transaction);
            await uow.RollbackAsync();
        }

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var dbSession = scope.ServiceProvider.GetRequiredService<IDbSession>();
            var dbContext = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();

            await uow.BeginAsync();
            await dbContext.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO knowledge.blobs (hash, size_bytes, mime_type, reference_count) VALUES ({commitBlobHash}, 5, 'text/plain', 1);");
            await dbSession.Connection!.ExecuteAsync(
                """
                INSERT INTO retrieval.chunks
                    (id, document_id, ordinal, content, locator, embedding_model, allowed_principals, index_profile, token_count)
                VALUES
                    (@id, @docId, 0, 'committed', '{}'::jsonb, 'm1', ARRAY['role:engineer'], 'docs', 2);
                """,
                new { id = commitChunkId, docId = commitDocId },
                transaction: dbSession.Transaction);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        var connectionFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using var verifyConn = await connectionFactory.OpenConnectionAsync();

        var rolledBackExists = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.blobs WHERE hash = @hash",
            new { hash = rollbackBlobHash });
        var committedBlobExists = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.blobs WHERE hash = @hash",
            new { hash = commitBlobHash });
        var committedChunkExists = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM retrieval.chunks WHERE id = @id",
            new { id = commitChunkId });

        Assert.Equal(0, rolledBackExists);
        Assert.Equal(1, committedBlobExists);
        Assert.Equal(1, committedChunkExists);
    }
}
