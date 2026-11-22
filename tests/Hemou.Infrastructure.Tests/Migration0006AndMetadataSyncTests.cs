using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class Migration0006AndMetadataSyncTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private ServiceProvider _provider = null!;

    public Task InitializeAsync()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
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
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task Migration0006_CreatesDocsPartialHnswIndex_DocumentMetadata_AndConversationTables()
    {
        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();

        var hnswIndexDef = await conn.ExecuteScalarAsync<string?>(
            """
            SELECT indexdef
            FROM pg_indexes
            WHERE schemaname = 'retrieval'
              AND tablename = 'chunks'
              AND indexname = 'ix_retrieval_chunks_docs_hnsw';
            """);

        Assert.NotNull(hnswIndexDef);
        Assert.Contains("USING hnsw", hnswIndexDef, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("vector(1024)", hnswIndexDef, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("index_profile = 'docs'", hnswIndexDef, StringComparison.OrdinalIgnoreCase);

        var tables = (await conn.QueryAsync<string>(
            """
            SELECT table_schema || '.' || table_name
            FROM information_schema.tables
            WHERE (table_schema = 'retrieval' AND table_name = 'document_metadata')
               OR (table_schema = 'conversation' AND table_name IN ('conversations', 'messages', 'message_citations'));
            """)).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains("retrieval.document_metadata", tables);
        Assert.Contains("conversation.conversations", tables);
        Assert.Contains("conversation.messages", tables);
        Assert.Contains("conversation.message_citations", tables);
    }

    [Fact]
    public async Task MetadataProjectionSync_UpsertAclRevisionFlipAndDelete_StayAtomicInUow()
    {
        var docId = Guid.NewGuid();
        var meta = new DocumentMetadataProjectionInput(
            docId,
            "docs-dev",
            "Drawing 1234-ME-DWG-001",
            "Drawing",
            "A",
            true,
            ["group:engineering"],
            new Dictionary<string, string>
            {
                ["drawing_number"] = "1234-ME-DWG-001",
                ["revision"] = "A"
            });

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.UpsertDocumentMetadataAsync(meta);
            await uow.RollbackAsync();
        }

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();

        var countAfterRollback = await conn.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM retrieval.document_metadata WHERE document_id = @id",
            new { id = docId });
        Assert.Equal(0, countAfterRollback);

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.UpsertDocumentMetadataAsync(meta);
            await uow.CommitAsync();
        }

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.UpdateDocumentAclAsync(docId, ["group:piping"]);
            await writer.UpdateRevisionStatusAsync([docId], isCurrentRevision: false, documentType: "Drawing");
            await uow.CommitAsync();
        }

        var row = await conn.QuerySingleAsync<(bool is_current_revision, string[] allowed_principals)>(
            "SELECT is_current_revision, allowed_principals FROM retrieval.document_metadata WHERE document_id = @id",
            new { id = docId });
        Assert.False(row.is_current_revision);
        Assert.Equal(["group:piping"], row.allowed_principals);

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.DeleteDocumentMetadataAsync(docId);
            await uow.CommitAsync();
        }

        var countAfterDelete = await conn.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM retrieval.document_metadata WHERE document_id = @id",
            new { id = docId });
        Assert.Equal(0, countAfterDelete);
    }
}
