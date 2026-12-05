using Dapper;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Infrastructure.Admin;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Caching;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Ocr;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class AdminOutboxTransactionTests(PostgresContainerFixture postgres)
{
    [Fact]
    public async Task AdminMutation_RolledBack_HasNoOutboxRow_Committed_HasExactlyOne()
    {
        new DbMigrationRunner(
            Options.Create(new DatabaseOptions { Hemou = postgres.ConnectionString }),
            NullLogger<DbMigrationRunner>.Instance).RunMigrations();

        await using var dataSource = NpgsqlDataSource.Create(postgres.ConnectionString);
        var store = CreateStore(dataSource);

        await using (var cleanConn = await dataSource.OpenConnectionAsync())
        {
            await cleanConn.ExecuteAsync("DELETE FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited';");
            await cleanConn.ExecuteAsync("DELETE FROM hemou_meta.admin_sources WHERE name IN ('tx-rollback-src', 'tx-commit-src');");
        }

        // 1. Rolled-back transaction -> 0 source rows and 0 outbox rows
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.UpsertSourceAsync(
                "tx-rollback-src",
                new AdminSourceDto("tx-rollback-src", "Document", ".", "docs", ["group:eng"], true, DateTimeOffset.UtcNow),
                "admin-1",
                CancellationToken.None,
                beforeCommitHook: (_, _) => throw new InvalidOperationException("Simulated failure before commit")));

        await using (var verifyConn = await dataSource.OpenConnectionAsync())
        {
            var srcCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.admin_sources WHERE name = 'tx-rollback-src';");
            var outboxCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited' AND payload_json::text LIKE '%tx-rollback-src%';");
            Assert.Equal(0, srcCount);
            Assert.Equal(0, outboxCount);
        }

        // 2. Committed transaction -> 1 source row and exactly 1 AdminChangeAudited outbox row
        await store.UpsertSourceAsync(
            "tx-commit-src",
            new AdminSourceDto("tx-commit-src", "Document", ".", "docs", ["group:eng"], true, DateTimeOffset.UtcNow),
            "admin-1",
            CancellationToken.None);

        await using (var verifyConn = await dataSource.OpenConnectionAsync())
        {
            var srcCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.admin_sources WHERE name = 'tx-commit-src';");
            var outboxCount = await verifyConn.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited' AND payload_json::text LIKE '%tx-commit-src%';");
            Assert.Equal(1, srcCount);
            Assert.Equal(1, outboxCount);
        }
    }

    private static AdminConfigurationStore CreateStore(NpgsqlDataSource dataSource) =>
        new(
            dataSource,
            new ConfigurationBuilder().Build(),
            new EmptySourceRegistry(),
            Options.Create(new FormatRegistryOptions()),
            new EmptyDocTypeRegistry(),
            Options.Create(new IndexProfileOptions()),
            Options.Create(new AiProviderOptions { Provider = "Ollama", ChatProvider = "Ollama", Endpoint = "http://127.0.0.1:11434", ChatModel = "llama3.2:3b", EmbeddingModel = "qwen3-embedding:0.6b", EmbeddingDimensions = 1024 }),
            Options.Create(new OcrOptions()),
            Options.Create(new ParsingOptions()),
            Options.Create(new IngestionOptions()),
            Options.Create(new CachingOptions()),
            new NoOpWakeup());

    private sealed class EmptySourceRegistry : IIngestionSourceRegistry
    {
        public IngestionSourceDescriptor? Get(string sourceName) => null;
        public IReadOnlyList<IngestionSourceDescriptor> List() => [];
    }

    private sealed class EmptyDocTypeRegistry : IDocumentTypeRegistry
    {
        public double DefaultConfidenceThreshold => 0.7;
        public IReadOnlyList<DocumentTypeDefinition> GetAllTypes() => [];
        public DocumentTypeDefinition? FindType(string name) => null;
        public IReadOnlyList<TitleBlockTemplate> GetTemplatesForType(string typeName) => [];
        public TitleBlockTemplate? FindTemplate(string templateId) => null;
    }

    private sealed class NoOpWakeup : IIngestionWakeupSignal
    {
        public void Signal() { }
    }
}
