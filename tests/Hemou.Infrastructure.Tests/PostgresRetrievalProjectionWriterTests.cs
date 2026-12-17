using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class PostgresRetrievalProjectionWriterTests(PostgresContainerFixture postgres) : IAsyncLifetime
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
                ["Hemou:Ai:EmbeddingDimensions"] = "4",
                ["Hemou:Ai:Temperature"] = "0.2",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingModel"] = "qwen3-embedding:0.6b",
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "4",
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
    public async Task ReplaceDocumentChunksAsync_WithoutActiveTransaction_Throws()
    {
        using var scope = _provider.CreateScope();
        var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            writer.ReplaceDocumentChunksAsync(Guid.NewGuid(), [], ["role:engineer"], "docs"));
    }

    [Fact]
    public async Task ReplaceWithinUow_RollbackLeavesChunksUnchanged_CommitPersistsAndUpdatesAcl()
    {
        var docId = Guid.NewGuid();
        var chunkInput = new ChunkProjectionInput(
            0,
            "Piping weld inspection requires 100% RT.",
            [0.1f, 0.2f, 0.3f, 0.4f],
            10,
            new ChunkLocatorDto(PageNumber: 2, SectionPath: "Spec > Welding"));

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.ReplaceDocumentChunksAsync(docId, [chunkInput], ["role:engineer"], "docs");
            await uow.RollbackAsync();
        }

        var connFactory = _provider.GetRequiredService<IDbConnectionFactory>();
        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            var count = await conn.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @docId", new { docId });
            Assert.Equal(0, count);
        }

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.ReplaceDocumentChunksAsync(docId, [chunkInput], ["role:engineer"], "docs");
            await uow.CommitAsync();
        }

        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            var row = await conn.QuerySingleAsync<(string DocumentType, bool IsCurrentRevision, string LocatorJson, string[] Principals)>(
                """
                SELECT document_type, is_current_revision, locator::text, allowed_principals
                FROM retrieval.chunks
                WHERE document_id = @docId
                """,
                new { docId });

            Assert.Equal("Generic", row.DocumentType);
            Assert.True(row.IsCurrentRevision);
            Assert.Contains("Spec > Welding", row.LocatorJson);
            Assert.Equal(["role:engineer"], row.Principals);
        }

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

            await uow.BeginAsync();
            await writer.UpdateDocumentAclAsync(docId, ["role:qa", "role:admin"]);
            await uow.CommitAsync();
        }

        await using (var conn = await connFactory.OpenConnectionAsync())
        {
            var principals = await conn.QuerySingleAsync<string[]>(
                "SELECT allowed_principals FROM retrieval.chunks WHERE document_id = @docId",
                new { docId });
            Assert.Equal(["role:qa", "role:admin"], principals);
        }
    }
}
