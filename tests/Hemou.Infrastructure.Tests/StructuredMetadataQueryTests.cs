using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class StructuredMetadataQueryTests(PostgresContainerFixture postgres) : IAsyncLifetime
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
                ["Hemou:Retrieval:StructuredQuery:MaxRows"] = "50",
                ["Hemou:Ingestion:EmbeddingBatchSize"] = "16"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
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
    public async Task AcM3_4_Us2ExpiringCertificates_ReturnsExact2AuthorizedWithEvidenceChunkIdsAndLocators()
    {
        await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await conn.OpenAsync();
            await conn.ExecuteAsync("TRUNCATE TABLE retrieval.chunks, retrieval.document_metadata;");
        }

        var refDate = new DateOnly(2026, 12, 1);
        var expSoon1 = Guid.NewGuid();
        var expSoon2 = Guid.NewGuid();
        var expLater1 = Guid.NewGuid();
        var expLater2 = Guid.NewGuid();
        var expSoonRestricted = Guid.NewGuid();

        using (var scope = _provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();
            var vec = new float[1024];
            vec[0] = 1.0f;

            await uow.BeginAsync();
            await SeedCertAsync(writer, expSoon1, "CERT-001", "2026-12-10", ["group:engineering"], vec);
            await SeedCertAsync(writer, expSoon2, "CERT-002", "2026-12-25", ["group:engineering"], vec);
            await SeedCertAsync(writer, expLater1, "CERT-003", "2027-03-01", ["group:engineering"], vec);
            await SeedCertAsync(writer, expLater2, "CERT-004", "2027-06-15", ["group:engineering"], vec);
            await SeedCertAsync(writer, expSoonRestricted, "CERT-999", "2026-12-05", ["group:restricted"], vec);
            await uow.CommitAsync();
        }

        using var queryScope = _provider.CreateScope();
        var mediator = queryScope.ServiceProvider.GetRequiredService<IMediator>();

        var result = await mediator.Send(new StructuredMetadataQuery(
            DocumentType: "Certificate",
            Predicates: [new StructuredMetadataPredicateDto("expiry_date", "WithinDays", "30")],
            CallerPrincipals: ["group:engineering"],
            ReferenceDate: refDate));

        Assert.False(result.IsRejected);
        Assert.Equal(2, result.Rows.Count);
        var docIds = result.Rows.Select(r => r.DocumentId).ToHashSet();
        Assert.Contains(expSoon1, docIds);
        Assert.Contains(expSoon2, docIds);
        Assert.DoesNotContain(expSoonRestricted, docIds);

        foreach (var row in result.Rows)
        {
            Assert.NotEmpty(row.Evidence);
            Assert.NotEqual(Guid.Empty, row.Evidence[0].ChunkId);
            Assert.Equal(1, row.Evidence[0].Locator.PageNumber);
        }

        // Unknown field / SQL injection rejected
        var rejected = await mediator.Send(new StructuredMetadataQuery(
            DocumentType: "Certificate",
            Predicates: [new StructuredMetadataPredicateDto("unknown_field; DROP TABLE retrieval.chunks", "Eq", "x")],
            CallerPrincipals: ["group:engineering"]));

        Assert.True(rejected.IsRejected);
        Assert.Empty(rejected.Rows);
    }

    private static async Task SeedCertAsync(
        IRetrievalProjectionWriter writer,
        Guid docId,
        string certNo,
        string expiryDate,
        string[] principals,
        float[] vec)
    {
        await writer.ReplaceDocumentChunksAsync(
            docId,
            [new ChunkProjectionInput(0, $"Material Test Certificate {certNo}, Expiry Date: {expiryDate}", vec, 12, new ChunkLocatorDto(PageNumber: 1, BboxLeft: 0.1, BboxBottom: 0.2, BboxRight: 0.8, BboxTop: 0.3), "Certificate", true)],
            principals,
            "docs");

        await writer.UpsertDocumentMetadataAsync(new DocumentMetadataProjectionInput(
            docId,
            "docs-certs",
            $"Certificate {certNo}",
            "Certificate",
            "1",
            true,
            principals,
            new Dictionary<string, string>
            {
                ["certificate_number"] = certNo,
                ["expiry_date"] = expiryDate
            }));
    }
}
