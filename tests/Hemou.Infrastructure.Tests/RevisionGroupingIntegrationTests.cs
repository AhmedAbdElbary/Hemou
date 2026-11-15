using Dapper;
using Hemou.Application;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Knowledge.Review;
using Hemou.Application.Retrieval.Contracts;
using Hemou.CorpusGenerator;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Parsing;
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
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;

namespace Hemou.Infrastructure.Tests;

[Collection(PostgresCollection.Name)]
public sealed class RevisionGroupingIntegrationTests(PostgresContainerFixture postgres, ITestOutputHelper output) : IAsyncLifetime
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
    public async Task X1Rollback_AfterSaveChanges_LeavesKnowledgeAndRetrievalUnchangedFromNewConnection()
    {
        var corpusDir = Path.Combine(_tempRoot, "corpus-rollback-x1");
        new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });
        var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
        var revBPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-B.pdf");
        var sourceName = $"src-{Guid.NewGuid():N}";
        var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

        await using var provider = BuildProvider(sourceName, corpusDir);

        Guid docAId;
        using (var seedScope = provider.CreateScope())
        {
            var uow = seedScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = seedScope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            docAId = (await svc.IngestFileAsync(
                new IngestFileItem("rev-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)),
                sourceDesc)).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        Guid? docBId = null;
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            using var scope = provider.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var dbSession = scope.ServiceProvider.GetRequiredService<IDbSession>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            try
            {
                var res = await svc.IngestFileAsync(
                    new IngestFileItem("rev-B.pdf", "1234-ME-DWG-001-rev-B.pdf", () => File.OpenRead(revBPath)),
                    sourceDesc);
                docBId = res.DocumentId;

                // Flush Knowledge writes to Postgres inside the open transaction
                await uow.SaveChangesAsync();

                // Prove inside the open transaction that Knowledge & Retrieval rows changed
                var inTxCurrent = await dbSession.Connection!.ExecuteScalarAsync<Guid?>(
                    "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = 'DRAWING:1234-ME-DWG-001';",
                    transaction: dbSession.Transaction);
                Assert.Equal(docBId, inTxCurrent);

                var inTxDocCount = await dbSession.Connection!.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM knowledge.documents WHERE id = @id;",
                    new { id = docBId },
                    transaction: dbSession.Transaction);
                Assert.Equal(1, inTxDocCount);

                // Inject failure AFTER SaveChangesAsync and before CommitAsync
                throw new InvalidOperationException("Simulated crash after SaveChangesAsync before commit.");
            }
            catch
            {
                await uow.RollbackAsync();
                throw;
            }
        });

        // Assert from a NEW connection that both knowledge and retrieval equal the pre-state snapshot
        var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
        await using var verifyConn = await connFactory.OpenConnectionAsync();

        var currentGroupDoc = await verifyConn.ExecuteScalarAsync<Guid?>(
            "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = 'DRAWING:1234-ME-DWG-001';");
        Assert.Equal(docAId, currentGroupDoc);

        var docBExists = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM knowledge.documents WHERE id = @id;",
            new { id = docBId!.Value });
        Assert.Equal(0, docBExists);

        var docACurrent = await verifyConn.ExecuteScalarAsync<bool>(
            "SELECT is_current_revision FROM knowledge.documents WHERE id = @id;",
            new { id = docAId });
        Assert.True(docACurrent);

        var chunkBCount = await verifyConn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = @id;",
            new { id = docBId.Value });
        var chunkACurrent = await verifyConn.ExecuteScalarAsync<bool>(
            "SELECT bool_and(is_current_revision) FROM retrieval.chunks WHERE document_id = @id;",
            new { id = docAId });
        Assert.Equal(0, chunkBCount);
        Assert.True(chunkACurrent);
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

    [Fact]
    public async Task ConcurrentReprocessOfSiblingRevisions_WithBarrier_ZeroDeadlocks_3Iterations()
    {
            var corpusDir = Path.Combine(_tempRoot, "corpus-reprocess-barrier");
            new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });
            var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
            var revBPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-B.pdf");

            for (var iteration = 0; iteration < 3; iteration++)
            {
                var sourceName = $"src-rep-{iteration}-{Guid.NewGuid():N}";
                var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

                Guid docAId;
                Guid docBId;
                await using (var seedProvider = BuildProvider(sourceName, corpusDir))
                {
                    using var scope = seedProvider.CreateScope();
                    var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                    await uow.BeginAsync();
                    docAId = (await svc.IngestFileAsync(new IngestFileItem("rev-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc)).DocumentId!.Value;
                    docBId = (await svc.IngestFileAsync(new IngestFileItem("rev-B.pdf", "1234-ME-DWG-001-rev-B.pdf", () => File.OpenRead(revBPath)), sourceDesc)).DocumentId!.Value;
                    await uow.SaveChangesAsync();
                    await uow.CommitAsync();
                }

                using var barrier = new Barrier(2);
                await using var provider = BuildProvider(sourceName, corpusDir, extractionBarrier: barrier);

                async Task ReprocessOneAsync(Guid docId)
                {
                    using var scope = provider.CreateScope();
                    var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var repo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
                    var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                    await uow.BeginAsync();
                    var doc = await repo.GetAsync(docId);
                    await svc.ReprocessFromBlobAsync(doc!, sourceDesc);
                    await uow.SaveChangesAsync();
                    await uow.CommitAsync();
                }

                await Task.WhenAll(ReprocessOneAsync(docAId), ReprocessOneAsync(docBId));

                var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
                await using var conn = await connFactory.OpenConnectionAsync();

                var groupCurrent = await conn.ExecuteScalarAsync<Guid?>(
                    "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = 'DRAWING:1234-ME-DWG-001';");
                Assert.Equal(docBId, groupCurrent);

                var currentDocs = (await conn.QueryAsync<Guid>(
                    "SELECT id FROM knowledge.documents WHERE id = ANY(@ids) AND is_current_revision = true;",
                    new { ids = new[] { docAId, docBId } })).ToList();
                Assert.Single(currentDocs);
                Assert.Equal(docBId, currentDocs[0]);

                var currentChunks = (await conn.QueryAsync<Guid>(
                    "SELECT DISTINCT document_id FROM retrieval.chunks WHERE document_id = ANY(@ids) AND is_current_revision = true;",
                    new { ids = new[] { docAId, docBId } })).ToList();
                Assert.Single(currentChunks);
                Assert.Equal(docBId, currentChunks[0]);
            }
    }

    [Fact]
    public async Task ConcurrentNewRevisionIngestVsReviewCorrection_WithBarrier_ZeroDeadlocks_3Iterations()
    {
            var dwgGen = new DrawingPdfGenerator();

            for (var iteration = 0; iteration < 3; iteration++)
            {
                var corpusDir = Path.Combine(_tempRoot, $"corpus-race-{iteration}");
                Directory.CreateDirectory(corpusDir);

                var dwgKey = $"6100-ME-DWG-{iteration:000}";
                var badPath = Path.Combine(corpusDir, "rev-bad.pdf");
                var revCPath = Path.Combine(corpusDir, "rev-C.pdf");

                await File.WriteAllBytesAsync(badPath, dwgGen.Generate(
                    TitleBlockTemplateSpec.IsoA3Standard,
                    new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "BAD-REV", ["drawing_title"] = "Race Test" },
                    ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-01 | Bad | J.S."]));

                await File.WriteAllBytesAsync(revCPath, dwgGen.Generate(
                    TitleBlockTemplateSpec.IsoA3Standard,
                    new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "C", ["drawing_title"] = "Race Test" },
                    ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["C | 2026-01-02 | Rev C | J.S."]));

                var sourceName = $"src-race-{iteration}-{Guid.NewGuid():N}";
                var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

                Guid docBadId;
                Guid reviewId;
                await using (var seedProvider = BuildProvider(sourceName, corpusDir))
                {
                    using var scope = seedProvider.CreateScope();
                    var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                    await uow.BeginAsync();
                    docBadId = (await svc.IngestFileAsync(new IngestFileItem("bad.pdf", "rev-bad.pdf", () => File.OpenRead(badPath)), sourceDesc)).DocumentId!.Value;
                    await uow.SaveChangesAsync();
                    await uow.CommitAsync();

                    var connFactory = seedProvider.GetRequiredService<IDbConnectionFactory>();
                    await using var conn = await connFactory.OpenConnectionAsync();
                    reviewId = await conn.ExecuteScalarAsync<Guid>(
                        "SELECT id FROM knowledge.review_items WHERE document_id = @id AND field_name = 'revision';",
                        new { id = docBadId });
                }

                await using var provider = BuildProvider(sourceName, corpusDir);

                async Task IngestRevCAsync()
                {
                    using var scope = provider.CreateScope();
                    var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                    var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                    await uow.BeginAsync();
                    await svc.IngestFileAsync(new IngestFileItem("rev-C.pdf", "rev-C.pdf", () => File.OpenRead(revCPath)), sourceDesc);
                    await uow.SaveChangesAsync();
                    await uow.CommitAsync();
                }

                async Task CorrectToRevAAsync()
                {
                    using var scope = provider.CreateScope();
                    var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                    var res = await mediator.Send(new SubmitReviewDecisionCommand(
                        reviewId,
                        ReviewDecision.Correct,
                        "group:engineering",
                        "A",
                        "Verified",
                        "revision",
                        ["group:engineering"]));
                    Assert.True(res.IsSuccess);
                }

                await Task.WhenAll(IngestRevCAsync(), CorrectToRevAAsync());

                var verifyFactory = provider.GetRequiredService<IDbConnectionFactory>();
                await using var verifyConn = await verifyFactory.OpenConnectionAsync();

                var docs = (await verifyConn.QueryAsync<(Guid Id, string Rev, bool IsCurrent)>(
                    "SELECT id, revision_label, is_current_revision FROM knowledge.documents WHERE source = @sourceName;",
                    new { sourceName })).ToList();
                Assert.Equal(2, docs.Count);
                Assert.Single(docs, d => d.IsCurrent);
                var winner = docs.Single(d => d.IsCurrent);
                Assert.Equal("C", winner.Rev);

                var groupCurrent = await verifyConn.ExecuteScalarAsync<Guid?>(
                    "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = @k;",
                    new { k = $"DRAWING:{dwgKey}" });
                Assert.Equal(winner.Id, groupCurrent);

                var currentChunkDocs = (await verifyConn.QueryAsync<Guid>(
                    "SELECT DISTINCT document_id FROM retrieval.chunks WHERE document_id = ANY(@ids) AND is_current_revision = true;",
                    new { ids = docs.Select(d => d.Id).ToArray() })).ToList();
                Assert.Single(currentChunkDocs);
                Assert.Equal(winner.Id, currentChunkDocs[0]);
            }
    }

    [Fact]
    public async Task DeleteMissingDocument_PromotesBestSurvivor_HandlesLastMember_AndPreservesCurrentOnNonCurrentDelete()
    {
            var corpusDir = Path.Combine(_tempRoot, "corpus-delete-recompute");
            Directory.CreateDirectory(corpusDir);

            var dwgGen = new DrawingPdfGenerator();
            var dwgKey = $"6200-ME-DWG-{Random.Shared.Next(100, 999)}";
            var revAPath = Path.Combine(corpusDir, "rev-A.pdf");
            var revBPath = Path.Combine(corpusDir, "rev-B.pdf");

            await File.WriteAllBytesAsync(revAPath, dwgGen.Generate(
                TitleBlockTemplateSpec.IsoA3Standard,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "A", ["drawing_title"] = "Delete Test" },
                ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["A | 2026-01-01 | Init | J.S."]));
            await File.WriteAllBytesAsync(revBPath, dwgGen.Generate(
                TitleBlockTemplateSpec.IsoA3Standard,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "B", ["drawing_title"] = "Delete Test" },
                ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["B | 2026-01-02 | Rev B | J.S."]));

            var sourceName = $"src-del-{Guid.NewGuid():N}";
            var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);
            await using var provider = BuildProvider(sourceName, corpusDir);

            Guid docAId;
            Guid docBId;
            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                docAId = (await svc.IngestFileAsync(new IngestFileItem("a.pdf", "rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc)).DocumentId!.Value;
                docBId = (await svc.IngestFileAsync(new IngestFileItem("b.pdf", "rev-B.pdf", () => File.OpenRead(revBPath)), sourceDesc)).DocumentId!.Value;
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            // (1) Delete current Rev B -> Rev A is promoted everywhere
            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var repo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                var docB = await repo.GetAsync(docBId);
                await svc.DeleteMissingDocumentAsync(docB!);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            var connFactory = provider.GetRequiredService<IDbConnectionFactory>();
            await using (var conn = await connFactory.OpenConnectionAsync())
            {
                var groupCurrent = await conn.ExecuteScalarAsync<Guid?>(
                    "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = @k;",
                    new { k = $"DRAWING:{dwgKey}" });
                Assert.Equal(docAId, groupCurrent);
                Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT is_current_revision FROM knowledge.documents WHERE id = @id;", new { id = docAId }));
                Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT bool_and(is_current_revision) FROM retrieval.chunks WHERE document_id = @id;", new { id = docAId }));
            }

            // (2) Delete last member Rev A -> group current is NULL and no current chunks remain
            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var repo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                var docA = await repo.GetAsync(docAId);
                await svc.DeleteMissingDocumentAsync(docA!);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            await using (var conn = await connFactory.OpenConnectionAsync())
            {
                var groupRow = await conn.QuerySingleAsync<(Guid Id, Guid? CurrentId)>(
                    "SELECT id, current_document_id FROM knowledge.revision_groups WHERE identity_key = @k;",
                    new { k = $"DRAWING:{dwgKey}" });
                Assert.Null(groupRow.CurrentId);
                var remainingChunks = await conn.ExecuteScalarAsync<int>(
                    "SELECT COUNT(*) FROM retrieval.chunks WHERE document_id = ANY(@ids);",
                    new { ids = new[] { docAId, docBId } });
                Assert.Equal(0, remainingChunks);
            }

            // (3) Re-ingest A & B (B current), delete non-current A -> B remains current unchanged
            Guid newAId;
            Guid newBId;
            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                newAId = (await svc.IngestFileAsync(new IngestFileItem("a2.pdf", "rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc)).DocumentId!.Value;
                newBId = (await svc.IngestFileAsync(new IngestFileItem("b2.pdf", "rev-B.pdf", () => File.OpenRead(revBPath)), sourceDesc)).DocumentId!.Value;
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            using (var scope = provider.CreateScope())
            {
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var repo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                var docA = await repo.GetAsync(newAId);
                await svc.DeleteMissingDocumentAsync(docA!);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            await using (var conn = await connFactory.OpenConnectionAsync())
            {
                var groupCurrent = await conn.ExecuteScalarAsync<Guid?>(
                    "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = @k;",
                    new { k = $"DRAWING:{dwgKey}" });
                Assert.Equal(newBId, groupCurrent);
                Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT is_current_revision FROM knowledge.documents WHERE id = @id;", new { id = newBId }));
                Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT bool_and(is_current_revision) FROM retrieval.chunks WHERE document_id = @id;", new { id = newBId }));
            }
    }

    [Fact]
    public async Task ReprocessDocumentsCommand_WithBumpedClassifierAndExtractorVersions_SelectsAndReprocesses2Candidates()
    {
            var corpusDir = Path.Combine(_tempRoot, "corpus-reprocess-ver");
            new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });
            var revAPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-A.pdf");
            var revBPath = Path.Combine(corpusDir, "drawings", "1234-ME-DWG-001-rev-B.pdf");
            var sourceName = $"src-ver-{Guid.NewGuid():N}";
            var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

            await using (var p1 = BuildProvider(sourceName, corpusDir, classifierVersion: "1.0.0", extractorVersion: "1.0.0"))
            {
                using var scope = p1.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                await svc.IngestFileAsync(new IngestFileItem("v1-A.pdf", "1234-ME-DWG-001-rev-A.pdf", () => File.OpenRead(revAPath)), sourceDesc);
                await svc.IngestFileAsync(new IngestFileItem("v1-B.pdf", "1234-ME-DWG-001-rev-B.pdf", () => File.OpenRead(revBPath)), sourceDesc);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            }

            await using var p2 = BuildProvider(sourceName, corpusDir, classifierVersion: "9.0.0", extractorVersion: "9.0.0");
            using (var scope = p2.CreateScope())
            {
                var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
                var res = await mediator.Send(new ReprocessDocumentsCommand(sourceName, OnlyOutdated: true));
                Assert.True(res.IsSuccess);
                Assert.Single(res.Value);
            }

            var worker = p2.GetRequiredService<IngestionWorker>();
            Assert.True(await worker.ProcessOneJobAsync(CancellationToken.None));

            var connFactory = p2.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();

            var jobRow = await conn.QuerySingleAsync<(string Status, int Discovered, int Processed, int Failed, string? Err)>(
                "SELECT status, discovered, processed, failed, error_message FROM knowledge.ingestion_jobs WHERE source = @sourceName ORDER BY requested_at DESC LIMIT 1;",
                new { sourceName });
            Assert.True(jobRow.Processed == 2 && jobRow.Failed == 0,
                $"Job status={jobRow.Status}, discovered={jobRow.Discovered}, processed={jobRow.Processed}, failed={jobRow.Failed}, err={jobRow.Err}");

            var versions = (await conn.QueryAsync<(string? ClsVer, string? ExtVer, bool IsOutdated)>(
                "SELECT classifier_version, extractor_version, is_outdated FROM knowledge.documents WHERE source = @sourceName;",
                new { sourceName })).ToList();
            Assert.Equal(2, versions.Count);
            Assert.All(versions, v =>
            {
                Assert.Equal("9.0.0", v.ClsVer);
                Assert.Equal("9.0.0", v.ExtVer);
                Assert.False(v.IsOutdated);
            });
    }

    [Fact]
    public async Task Reprocess_WhenConcurrentReviewAddsHumanNoteBeforeLock_PreservesNoteInMetadataFieldsAndChunks()
    {
            var corpusDir = Path.Combine(_tempRoot, "corpus-r1-note");
            Directory.CreateDirectory(corpusDir);

            var dwgGen = new DrawingPdfGenerator();
            var dwgKey = $"6300-ME-DWG-{Random.Shared.Next(100, 999)}";
            var filePath = Path.Combine(corpusDir, "dwg.pdf");
            await File.WriteAllBytesAsync(filePath, dwgGen.Generate(
                TitleBlockTemplateSpec.IsoA3Standard,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "BAD-REV", ["drawing_title"] = "R1 Note Test" },
                ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-01 | Init | J.S."]));

            var sourceName = $"src-r1-{Guid.NewGuid():N}";
            var sourceDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);

            Guid docId;
            Guid reviewId;
            await using (var seedProvider = BuildProvider(sourceName, corpusDir))
            {
                using var scope = seedProvider.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                docId = (await svc.IngestFileAsync(new IngestFileItem("dwg.pdf", "dwg.pdf", () => File.OpenRead(filePath)), sourceDesc)).DocumentId!.Value;
                await uow.SaveChangesAsync();
                await uow.CommitAsync();

                var connFactory = seedProvider.GetRequiredService<IDbConnectionFactory>();
                await using var conn = await connFactory.OpenConnectionAsync();
                reviewId = await conn.ExecuteScalarAsync<Guid>(
                    "SELECT id FROM knowledge.review_items WHERE document_id = @id AND field_name = 'revision';",
                    new { id = docId });
            }

            // Replace file content on disk so we also prove replaced blob_hash survives ReloadFreshAsync
            var updatedBytes = dwgGen.Generate(
                TitleBlockTemplateSpec.IsoA3Standard,
                new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "BAD-REV", ["drawing_title"] = "R1 Note Test Updated" },
                ["1. Updated note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-02 | Updated | J.S."]);
            await File.WriteAllBytesAsync(filePath, updatedBytes);
            var expectedBlobHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(updatedBytes)).ToLowerInvariant();

            var enteredPreLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releasePreLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var recorder = new RecordingEmbeddingGenerator(4);

            await using var provider = BuildProvider(
                sourceName,
                corpusDir,
                recorder: recorder,
                preLockAsyncHook: async () =>
                {
                    enteredPreLock.TrySetResult();
                    await releasePreLock.Task;
                });

            var ingestTask = Task.Run(async () =>
            {
                using var scope = provider.CreateScope();
                var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
                await uow.BeginAsync();
                await svc.IngestFileAsync(new IngestFileItem("dwg.pdf", "dwg.pdf", () => File.OpenRead(filePath)), sourceDesc);
                await uow.SaveChangesAsync();
                await uow.CommitAsync();
            });

            await enteredPreLock.Task;

            // Commit human review adding review_note='PRESERVE-HUMAN-NOTE' while ingest is paused pre-lock
            using (var reviewScope = provider.CreateScope())
            {
                var mediator = reviewScope.ServiceProvider.GetRequiredService<IMediator>();
                var res = await mediator.Send(new SubmitReviewDecisionCommand(
                    reviewId,
                    ReviewDecision.Correct,
                    "group:engineering",
                    "PRESERVE-HUMAN-NOTE",
                    "Human note added concurrently",
                    "review_note",
                    ["group:engineering"]));
                Assert.True(res.IsSuccess);
            }

            releasePreLock.TrySetResult();
            await ingestTask;

            var verifyFactory = provider.GetRequiredService<IDbConnectionFactory>();
            await using var verifyConn = await verifyFactory.OpenConnectionAsync();

            var docRow = await verifyConn.QuerySingleAsync<(string BlobHash, string? ReviewNote)>(
                "SELECT blob_hash, metadata ->> 'review_note' FROM knowledge.documents WHERE id = @id;",
                new { id = docId });
            Assert.Equal(expectedBlobHash, docRow.BlobHash.TrimEnd());
            Assert.Equal("PRESERVE-HUMAN-NOTE", docRow.ReviewNote);

            var fieldRow = await verifyConn.QuerySingleAsync<(string Value, bool IsHumanCorrected)>(
                "SELECT value, is_human_corrected FROM knowledge.extracted_fields WHERE document_id = @id AND field_name = 'review_note';",
                new { id = docId });
            Assert.Equal("PRESERVE-HUMAN-NOTE", fieldRow.Value);
            Assert.True(fieldRow.IsHumanCorrected);

            var chunkContents = (await verifyConn.QueryAsync<string>(
                "SELECT content FROM retrieval.chunks WHERE document_id = @id;",
                new { id = docId })).ToList();
            Assert.Contains(chunkContents, c => c.Contains("PRESERVE-HUMAN-NOTE", StringComparison.Ordinal));
            Assert.Contains(recorder.CapturedTexts, t => t.Contains("PRESERVE-HUMAN-NOTE", StringComparison.Ordinal));
    }

    private ServiceProvider BuildProvider(
        string sourceName,
        string sourceDir,
        RecordingEmbeddingGenerator? recorder = null,
            string extractorVersion = "1.0.0",
            string classifierVersion = "1.0.0",
            bool throwOnRevisionSync = false,
            Barrier? extractionBarrier = null,
            Func<Task>? preLockAsyncHook = null)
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
        services.AddLogging(b => b.AddProvider(new XunitLoggerProvider(output)));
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
        services.AddSingleton(new IngestionPipelineIntegrationTests.IndexingEventRecorder());

        if (throwOnRevisionSync)
        {
            services.RemoveAll<IRetrievalProjectionWriter>();
            services.AddScoped<IRetrievalProjectionWriter>(sp =>
                new ThrowingOnRevisionSyncWriter(
                    new PostgresRetrievalProjectionWriter(
                        sp.GetRequiredService<IDbSession>(),
                        sp.GetRequiredService<IIndexProfileProvider>())));
        }

        if (extractionBarrier is not null || preLockAsyncHook is not null)
        {
            var innerExtractor = services.BuildServiceProvider().GetRequiredService<IMetadataExtractor>();
            services.RemoveAll<IMetadataExtractor>();
            services.AddSingleton<IMetadataExtractor>(new BarrierMetadataExtractor(innerExtractor, extractionBarrier, preLockAsyncHook));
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

        public Task UpsertDocumentMetadataAsync(DocumentMetadataProjectionInput metadata, CancellationToken cancellationToken = default) =>
            inner.UpsertDocumentMetadataAsync(metadata, cancellationToken);

        public Task DeleteDocumentMetadataAsync(Guid documentId, CancellationToken cancellationToken = default) =>
            inner.DeleteDocumentMetadataAsync(documentId, cancellationToken);
    }

    private sealed class BarrierMetadataExtractor(
        IMetadataExtractor inner,
        Barrier? barrier,
        Func<Task>? asyncHook = null) : IMetadataExtractor
    {
        public string ExtractorVersion => inner.ExtractorVersion;

        public async Task<ExtractionResult> ExtractAsync(
            ParsedDocument document,
            string documentType,
            string fileName,
            CancellationToken cancellationToken = default)
        {
            var result = await inner.ExtractAsync(document, documentType, fileName, cancellationToken);
            barrier?.SignalAndWait(TimeSpan.FromSeconds(10));
            if (asyncHook is not null)
                await asyncHook();
            return result;
        }
    }

    private sealed class XunitLoggerProvider(ITestOutputHelper output) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new XunitLogger(output, categoryName);
        public void Dispose() { }

        private sealed class XunitLogger(ITestOutputHelper output, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                output.WriteLine($"[{logLevel}] {category}: {formatter(state, exception)} {exception}");
            }
        }
    }
}
