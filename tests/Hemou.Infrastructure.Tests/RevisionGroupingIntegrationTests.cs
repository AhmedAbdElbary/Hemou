using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Retrieval.Contracts;
using Hemou.CorpusGenerator;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Ai;
using Hemou.Infrastructure.Knowledge.Chunking;
using Hemou.Infrastructure.Knowledge.Classification;
using Hemou.Infrastructure.Knowledge.Extraction;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Hemou.Infrastructure.Knowledge.Intelligence;
using Hemou.Infrastructure.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Queries;
using Hemou.Infrastructure.Knowledge.Revisions;
using Hemou.Infrastructure.Knowledge.Storage;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Retrieval;
using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class RevisionGroupingIntegrationTests(PostgresContainerFixture postgres) : IAsyncLifetime
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-rev-{Guid.NewGuid():N}");

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ConcurrentRevisionIngestion_SerializesWithAdvisoryLock_LeavesSingleCurrentEverywhere()
    {
        var corpusDir = Path.Combine(_tempRoot, "corpus-concurrent");
        new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });

        var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
        var revBPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-B.pdf");
        var sourceName = $"src-{Guid.NewGuid():N}";
        var embeddingRecorder = new RecordingEmbeddingGenerator(4);

        await using var provider = BuildProvider(sourceName, corpusDir, embeddingRecorder);
        var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

        async Task IngestOneAsync(string filePath, string externalId)
        {
            using var scope = provider.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            await svc.IngestFileAsync(
                new IngestFileItem(externalId, Path.GetFileName(filePath), () => File.OpenRead(filePath)),
                sourceDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        await Task.WhenAll(
            IngestOneAsync(revAPath, "rev-A.pdf"),
            IngestOneAsync(revBPath, "rev-B.pdf"));

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connFactory.OpenConnectionAsync();

        var groupRow = await conn.QuerySingleAsync<(Guid Id, Guid? CurrentDocId)>(
            "SELECT id, current_document_id FROM knowledge.revision_groups WHERE identity_key = 'DRAWING:1234-ME-DWG-001';");
        Assert.NotNull(groupRow.CurrentDocId);

        var docs = (await conn.QueryAsync<(Guid Id, string RevisionLabel, bool IsCurrent)>(
            "SELECT id, revision_label, is_current_revision FROM knowledge.documents WHERE source = @sourceName;",
            new { sourceName })).ToList();

        Assert.Equal(2, docs.Count);
        Assert.Single(docs, d => d.IsCurrent);
        var currentDoc = docs.Single(d => d.IsCurrent);
        Assert.Equal("B", currentDoc.RevisionLabel);
        Assert.Equal(groupRow.CurrentDocId, currentDoc.Id);

        var currentChunkDocs = (await conn.QueryAsync<Guid>(
            "SELECT DISTINCT document_id FROM retrieval.chunks WHERE document_id = ANY(@ids) AND is_current_revision = true;",
            new { ids = docs.Select(d => d.Id).ToArray() })).ToList();
        Assert.Single(currentChunkDocs);
        Assert.Equal(currentDoc.Id, currentChunkDocs[0]);

        // Embedding text includes metadata
        Assert.Contains(embeddingRecorder.CapturedTexts, t => t.Contains("1234-ME-DWG-001", StringComparison.Ordinal));

        // Default library query returns current revisions only
        using var queryScope = provider.CreateScope();
        var mediator = queryScope.ServiceProvider.GetRequiredService<IMediator>();
        var listResult = await mediator.Send(new ListDocumentsQuery(1, 20, null, null, sourceName, null, null, null, ["group:engineering"]));
        Assert.Single(listResult.Items);
        Assert.Equal(currentDoc.Id, listResult.Items[0].Id);
    }

    [Fact]
    public async Task X1Rollback_BetweenKnowledgeSaveAndProjectionWrite_LeavesNeitherSideModified()
    {
        var corpusDir = Path.Combine(_tempRoot, "corpus-rollback");
        new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });
        var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
        var sourceName = $"src-{Guid.NewGuid():N}";

        await using var provider = BuildProvider(sourceName, corpusDir, throwOnRevisionSync: true);
        var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            using var scope = provider.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            try
            {
                await svc.IngestFileAsync(
                    new IngestFileItem("rollback-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)),
                    sourceDesc);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }
            catch
            {
                await uow.RollbackAsync();
                throw;
            }
        });

        var capturedDocId = ThrowingOnRevisionSyncWriter.LastCapturedDocumentId;
        Assert.NotNull(capturedDocId);
        Assert.NotEqual(Guid.Empty, capturedDocId.Value);

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connFactory.OpenConnectionAsync();

        var docCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.documents WHERE id = @docId;",
            new { docId = capturedDocId.Value });
        var groupCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.revision_groups WHERE identity_key = 'DRAWING:1234-ME-DWG-001' AND current_document_id = @docId;",
            new { docId = capturedDocId.Value });
        var chunkCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @docId;",
            new { docId = capturedDocId.Value });

        Assert.Equal(0, docCount);
        Assert.Equal(0, groupCount);
        Assert.Equal(0, chunkCount);
    }

    [Fact]
    public async Task UnrecognizedRevision_IsNeverMarkedCurrent_AndCreatesPendingReviewItem()
    {
        var corpusDir = Path.Combine(_tempRoot, "corpus-unrec");
        Directory.CreateDirectory(corpusDir);

        var template = TitleBlockTemplateSpec.IsoA3Standard;
        var dwgGen = new DrawingPdfGenerator();
        var pdfBytes = dwgGen.Generate(
            template,
            new Dictionary<string, string>
            {
                ["drawing_number"] = "8888-ME-DWG-001",
                ["revision"] = "DRAFT-XYZ",
                ["drawing_title"] = "Unrecognized Rev Drawing",
                ["equipment_tag"] = "P-101"
            },
            ["1. Test note."],
            ["1 | P-101 | Pump | 1 | SS316"],
            ["DRAFT-XYZ | 2026-01-01 | Test | J.S."]);

        var filePath = Path.Combine(corpusDir, "8888-ME-DWG-001.pdf");
        await File.WriteAllBytesAsync(filePath, pdfBytes);

        var sourceName = $"src-{Guid.NewGuid():N}";
        await using var provider = BuildProvider(sourceName, corpusDir);
        var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

        using (var scope = provider.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            await svc.IngestFileAsync(
                new IngestFileItem("8888-ME-DWG-001.pdf", "8888-ME-DWG-001.pdf", () => File.OpenRead(filePath)),
                sourceDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using var conn = await connFactory.OpenConnectionAsync();

        var docRow = await conn.QuerySingleAsync<(Guid Id, string Status, bool IsCurrent)>(
            "SELECT id, status, is_current_revision FROM knowledge.documents WHERE source = @sourceName;",
            new { sourceName });

        Assert.Equal("NeedsReview", docRow.Status);
        Assert.False(docRow.IsCurrent);

        var reviewCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.review_items WHERE document_id = @id AND status = 'Pending' AND field_name = 'revision';",
            new { id = docRow.Id });
        Assert.Equal(1, reviewCount);
    }

    [Fact]
    public async Task ExtractorVersionBump_TriggersReingestionOfOlderDocuments()
    {
        var corpusDir = Path.Combine(_tempRoot, "corpus-version");
        new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });
        var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

        await using (var p1 = BuildProvider(sourceName, corpusDir, extractorVersion: "1.0.0"))
        {
            using var scope = p1.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            var r1 = await svc.IngestFileAsync(new IngestFileItem("ver-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
            Assert.Equal(FileIngestionOutcome.Processed, r1.Outcome);
        }

        await using (var p2 = BuildProvider(sourceName, corpusDir, extractorVersion: "1.1.0"))
        {
            using var scope = p2.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            var r2 = await svc.IngestFileAsync(new IngestFileItem("ver-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
            Assert.Equal(FileIngestionOutcome.Processed, r2.Outcome);

            var connFactory = p2.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            var extVer = await conn.ExecuteScalarAsync<string>(
                "SELECT extractor_version FROM knowledge.documents WHERE source = @sourceName AND external_id = 'ver-A.pdf';",
                new { sourceName });
            Assert.Equal("1.1.0", extVer);
        }
    }

    [Fact]
    public async Task ReingestingCurrentDocWithUnrecognizedRevision_HandsOverCurrentToBestSibling()
    {
            var corpusDir = Path.Combine(_tempRoot, "corpus-handover");
            Directory.CreateDirectory(corpusDir);

            var dwgGen = new DrawingPdfGenerator();
            var template = TitleBlockTemplateSpec.IsoA3Standard;
            var dwgKey = $"7777-ME-DWG-{Random.Shared.Next(100, 999)}";
            var revAPath = Path.Combine(corpusDir, "rev-A.pdf");
            var revBPath = Path.Combine(corpusDir, "rev-B.pdf");

            await File.WriteAllBytesAsync(revAPath, dwgGen.Generate(
                template,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "A", ["drawing_title"] = "Handover Test" },
                ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["A | 2026-01-01 | Init | J.S."]));

            await File.WriteAllBytesAsync(revBPath, dwgGen.Generate(
                template,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "B", ["drawing_title"] = "Handover Test" },
                ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["B | 2026-01-02 | Rev B | J.S."]));

            var sourceName = $"src-{Guid.NewGuid():N}";
            await using var provider = BuildProvider(sourceName, corpusDir);
            var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

            Guid docAId;
            Guid docBId;
            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                docAId = (await svc.IngestFileAsync(new IngestFileItem("rev-A.pdf", "rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc)).DocumentId!.Value;
                docBId = (await svc.IngestFileAsync(new IngestFileItem("rev-B.pdf", "rev-B.pdf", () => File.OpenRead(revBPath)), sourceDesc)).DocumentId!.Value;
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            // Now overwrite rev-B with an unrecognized revision label
            await File.WriteAllBytesAsync(revBPath, dwgGen.Generate(
                template,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "BAD-REV", ["drawing_title"] = "Handover Test" },
                ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-03 | Bad | J.S."]));

            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                await svc.IngestFileAsync(new IngestFileItem("rev-B.pdf", "rev-B.pdf", () => File.OpenRead(revBPath)), sourceDesc);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();

            var groupCurrent = await conn.ExecuteScalarAsync<Guid?>(
                "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = @key;",
                new { key = $"DRAWING:{dwgKey}" });
            Assert.Equal(docAId, groupCurrent);

            var docACurrent = await conn.ExecuteScalarAsync<bool>("SELECT is_current_revision FROM knowledge.documents WHERE id = @id;", new { id = docAId });
            var docBCurrent = await conn.ExecuteScalarAsync<bool>("SELECT is_current_revision FROM knowledge.documents WHERE id = @id;", new { id = docBId });
            var docBStatus = await conn.ExecuteScalarAsync<string>("SELECT status FROM knowledge.documents WHERE id = @id;", new { id = docBId });
            Assert.True(docACurrent);
            Assert.False(docBCurrent);
            Assert.Equal("NeedsReview", docBStatus);

            var chunkACurrent = await conn.ExecuteScalarAsync<bool>("SELECT bool_and(is_current_revision) FROM retrieval.chunks WHERE document_id = @id;", new { id = docAId });
            var chunkBCurrent = await conn.ExecuteScalarAsync<bool>("SELECT bool_or(is_current_revision) FROM retrieval.chunks WHERE document_id = @id;", new { id = docBId });
            Assert.True(chunkACurrent);
            Assert.False(chunkBCurrent);
    }

    [Fact]
    public async Task ClassifierVersionBump_TriggersReingestionOfOlderDocuments()
    {
            var corpusDir = Path.Combine(_tempRoot, "corpus-cls-version");
            new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });
            var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
            var sourceName = $"src-{Guid.NewGuid():N}";
            var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

            await using (var p1 = BuildProvider(sourceName, corpusDir, classifierVersion: "1.0.0"))
            {
                using var scope = p1.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                var r1 = await svc.IngestFileAsync(new IngestFileItem("cls-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
                Assert.Equal(FileIngestionOutcome.Processed, r1.Outcome);
            }

            await using (var p2 = BuildProvider(sourceName, corpusDir, classifierVersion: "2.0.0"))
            {
                using var scope = p2.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                var r2 = await svc.IngestFileAsync(new IngestFileItem("cls-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
                Assert.Equal(FileIngestionOutcome.Processed, r2.Outcome);

                var connFactory = p2.GetRequiredService<IDbConnectionFactory>();
                await using var conn = await connFactory.OpenConnectionAsync();
                var clsVer = await conn.ExecuteScalarAsync<string>(
                    "SELECT classifier_version FROM knowledge.documents WHERE source = @sourceName AND external_id = 'cls-A.pdf';",
                    new { sourceName });
                Assert.Equal("2.0.0", clsVer);
            }
    }

    private ServiceProvider BuildProvider(
        string sourceName,
        string sourceDir,
        RecordingEmbeddingGenerator? recorder = null,
            string extractorVersion = "1.0.0",
            string classifierVersion = "1.0.0",
            bool throwOnRevisionSync = false)
    {
        var apiSettingsPath = LocateApiAppSettings();
        var config = new ConfigurationBuilder()
            .AddJsonFile(apiSettingsPath, optional: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
                ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
                ["Hemou:Ai:EmbeddingDimensions"] = "4",
                ["Hemou:BlobStore:LocalRootPath"] = Path.Combine(_tempRoot, "blobs"),
                ["Hemou:Knowledge:IndexProfiles:docs:EmbeddingDimensions"] = "4",
                ["Hemou:DocumentIntelligence:Classification:ClassifierVersion"] = classifierVersion,
                ["Hemou:DocumentIntelligence:Extraction:ExtractorVersion"] = extractorVersion,
                ["Hemou:Ingestion:MaxConcurrency"] = "4",
                ["Hemou:Ingestion:Sources:0:Name"] = sourceName,
                ["Hemou:Ingestion:Sources:0:Kind"] = "LocalFolder",
                ["Hemou:Ingestion:Sources:0:RootPath"] = sourceDir,
                ["Hemou:Ingestion:Sources:0:IndexProfile"] = "docs",
                ["Hemou:Ingestion:Sources:0:AllowedPrincipals:0"] = "group:engineering"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMediator(o => o.ServiceLifetime = ServiceLifetime.Scoped);
        services.AddHemouApplication();
        services.AddHemouAi(config);
        services.AddHemouPersistence(config);
        services.AddHemouKnowledgeStorage(config);
        services.AddHemouKnowledgeFormats(config);
        services.AddHemouKnowledgeParsing(config);
        services.AddHemouKnowledgeIntelligence(config);
        services.AddHemouKnowledgeClassification(config);
        services.AddHemouKnowledgeExtraction(config);
        services.AddHemouKnowledgeRevisions(config);
        services.AddHemouKnowledgeChunking(config);
        services.AddHemouKnowledgeIngestion(config);
        services.AddHemouKnowledgeQueries(config);
        services.AddHemouRetrieval(config);

        services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
        services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(recorder ?? new RecordingEmbeddingGenerator(4));

        if (throwOnRevisionSync)
        {
            services.RemoveAll<IRetrievalProjectionWriter>();
            services.AddScoped<IRetrievalProjectionWriter>(sp =>
                new ThrowingOnRevisionSyncWriter(
                    new PostgresRetrievalProjectionWriter(
                        sp.GetRequiredService<IDbSession>(),
                        sp.GetRequiredService<IIndexProfileProvider>())));
        }

        var provider = services.BuildServiceProvider();
        provider.GetRequiredService<DbMigrationRunner>().RunMigrations();
        return provider;
    }

    private static string LocateApiAppSettings()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Hemou.Api", "appsettings.json");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException("Could not locate src/Hemou.Api/appsettings.json.");
    }

    private sealed class RecordingEmbeddingGenerator(int dims) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public List<string> CapturedTexts { get; } = [];

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var list = values.ToList();
            lock (CapturedTexts)
                CapturedTexts.AddRange(list);

            var embeddings = list
                .Select(_ => new Embedding<float>(Enumerable.Range(0, dims).Select(i => 0.1f * (i + 1)).ToArray()))
                .ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(embeddings));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class ThrowingOnRevisionSyncWriter(IRetrievalProjectionWriter inner) : IRetrievalProjectionWriter
    {
        public static Guid? LastCapturedDocumentId { get; private set; }

        public Task ReplaceDocumentChunksAsync(
            Guid documentId,
            IReadOnlyList<ChunkProjectionInput> chunks,
            IReadOnlyCollection<string> allowedPrincipals,
            string profileName,
            CancellationToken cancellationToken = default)
        {
            LastCapturedDocumentId = documentId;
            return inner.ReplaceDocumentChunksAsync(documentId, chunks, allowedPrincipals, profileName, cancellationToken);
        }

        public Task UpdateDocumentAclAsync(
            Guid documentId,
            IReadOnlyCollection<string> allowedPrincipals,
            CancellationToken cancellationToken = default) =>
            inner.UpdateDocumentAclAsync(documentId, allowedPrincipals, cancellationToken);

        public Task UpdateRevisionStatusAsync(
            IReadOnlyCollection<Guid> documentIds,
            bool isCurrentRevision,
            string? documentType = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated failure during X1 revision sync.");

        public Task DeleteDocumentChunksAsync(Guid documentId, CancellationToken cancellationToken = default) =>
            inner.DeleteDocumentChunksAsync(documentId, cancellationToken);
    }
}
