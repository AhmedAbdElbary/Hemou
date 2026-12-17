using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Knowledge.Review;
using Hemou.Application.Retrieval.Contracts;
using Hemou.CorpusGenerator;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class ReviewAndDocumentIntelligenceEndpointsTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-m2-api-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task MixedAcl_ReviewQueueDecisionChunksAndRevisionHistory_HideRestrictedDocuments()
    {
        var corpusDir = Path.Combine(_tempRoot, "mixed-acl");
        Directory.CreateDirectory(corpusDir);

        var dwgGen = new DrawingPdfGenerator();
        var template = TitleBlockTemplateSpec.IsoA3Standard;
        var dwgKey = $"5555-ME-DWG-{Random.Shared.Next(100, 999)}";
        var revAPath = Path.Combine(corpusDir, "rev-A.pdf");
        var revBPath = Path.Combine(corpusDir, "rev-B.pdf");

        await File.WriteAllBytesAsync(revAPath, dwgGen.Generate(
            template,
            new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "A", ["drawing_title"] = "Accessible Rev A" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["A | 2026-01-01 | Init | J.S."]));

        // Restricted current revision (Rev B > Rev A) missing drawing_title so it also creates a ReviewItem (H6)
        await File.WriteAllBytesAsync(revBPath, dwgGen.Generate(
            template,
            new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "B" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["B | 2026-01-02 | Restricted | J.S."]));

        var publicSource = $"pub-{Guid.NewGuid():N}";
        var secretSource = $"sec-{Guid.NewGuid():N}";

        using var factory = CreateConfiguredFactory(
            principals: ["group:engineering"],
            extraConfig: new Dictionary<string, string?>());
        using var client = CreateDocControllerClient(factory);

        Guid docAId;
        Guid docBId;
        Guid secretReviewId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            docAId = (await svc.IngestFileAsync(
                new IngestFileItem("a.pdf", "rev-A.pdf", () => File.OpenRead(revAPath)),
                new IngestionSourceDescriptor(publicSource, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]))).DocumentId!.Value;
            docBId = (await svc.IngestFileAsync(
                new IngestFileItem("b.pdf", "rev-B.pdf", () => File.OpenRead(revBPath)),
                new IngestionSourceDescriptor(secretSource, KnowledgeSourceKind.Document, corpusDir, "docs", ["role:executive"]))).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            secretReviewId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM knowledge.review_items WHERE document_id = @id;",
                new { id = docBId });
        }

        // Caller in group:engineering must NOT see secret doc's review item
        var reviewList = await client.GetFromJsonAsync<PagedResult<ReviewItemDto>>("/api/review/items?status=Pending");
        Assert.NotNull(reviewList);
        Assert.DoesNotContain(reviewList.Items, i => i.DocumentId == docBId);

        // Decision on restricted review item returns 404 (not 403)
        using var decisionResp = await client.PostAsJsonAsync(
            $"/api/review/items/{secretReviewId}/decision",
            new { decision = ReviewDecision.Accept, reviewer = "user:eng" });
        Assert.Equal(HttpStatusCode.NotFound, decisionResp.StatusCode);

        // Direct GET of restricted current revision returns 404 (H6)
        using var secDocResp = await client.GetAsync($"/api/knowledge/documents/{docBId}");
        Assert.Equal(HttpStatusCode.NotFound, secDocResp.StatusCode);

        // Chunks on restricted doc return 404; chunks on accessible doc succeed (Admin + ACL)
        using var adminClient = factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("admin-chunks-1", ["Admin"], ["engineering"]));

        using var secChunksResp = await adminClient.GetAsync($"/api/knowledge/documents/{docBId}/chunks");
        Assert.Equal(HttpStatusCode.NotFound, secChunksResp.StatusCode);

        using var pubChunksResp = await adminClient.GetAsync($"/api/knowledge/documents/{docAId}/chunks");
        Assert.Equal(HttpStatusCode.OK, pubChunksResp.StatusCode);

        // Revision history on accessible doc omits restricted sibling
        var detail = await client.GetFromJsonAsync<DocumentDetailDto>($"/api/knowledge/documents/{docAId}");
        Assert.NotNull(detail);
        Assert.Single(detail.RevisionHistory);
        Assert.Equal(docAId, detail.RevisionHistory[0].DocumentId);
        Assert.DoesNotContain(detail.RevisionHistory, r => r.DocumentId == docBId);
    }

    [Fact]
    public async Task AcceptedCorrection_RebuildsChunksAtomically_AndSurvivesReprocess()
    {
        var corpusDir = Path.Combine(_tempRoot, "review-correct");
        Directory.CreateDirectory(corpusDir);

        var dwgGen = new DrawingPdfGenerator();
        var template = TitleBlockTemplateSpec.IsoA3Standard;
        var dwgKey = $"6666-ME-DWG-{Random.Shared.Next(100, 999)}";
        var dwgPath = Path.Combine(corpusDir, "dwg-bad-rev.pdf");

        await File.WriteAllBytesAsync(dwgPath, dwgGen.Generate(
            template,
            new Dictionary<string, string>
            {
                ["drawing_number"] = dwgKey,
                ["revision"] = "BAD-REV",
                ["drawing_title"] = "Correction Test Drawing",
                ["equipment_tag"] = "P-101"
            },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-01 | Init | J.S."]));

        var sourceName = $"src-{Guid.NewGuid():N}";
        using var factory = CreateConfiguredFactory(
            principals: ["group:engineering"],
            extraConfig: new Dictionary<string, string?>
            {
                ["Hemou:Ingestion:Sources:0:Name"] = sourceName,
                ["Hemou:Ingestion:Sources:0:Kind"] = "LocalFolder",
                ["Hemou:Ingestion:Sources:0:RootPath"] = corpusDir,
                ["Hemou:Ingestion:Sources:0:IndexProfile"] = "docs",
                ["Hemou:Ingestion:Sources:0:AllowedPrincipals:0"] = "group:engineering"
            });
        using var client = CreateDocControllerClient(factory);

        Guid docId;
        Guid reviewId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            docId = (await svc.IngestFileAsync(
                new IngestFileItem("dwg.pdf", "dwg-bad-rev.pdf", () => File.OpenRead(dwgPath)),
                new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]))).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            reviewId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM knowledge.review_items WHERE document_id = @id AND field_name = 'revision';",
                new { id = docId });
        }

        // Submit Correct decision with spoofed reviewer in body -> server must ignore it and use caller principal (H1)
        using var resp = await client.PostAsJsonAsync(
            $"/api/review/items/{reviewId}/decision",
            new { decision = ReviewDecision.Correct, reviewer = "spoofed@evil.com", correctedValue = "B", decisionNote = "Verified title block" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var decidedItem = await resp.Content.ReadFromJsonAsync<ReviewItemDto>();
        Assert.NotNull(decidedItem);
        Assert.Equal("user:doccontrol-1", decidedItem.Reviewer);

        // Verify other pending review item keeps document NeedsReview until all pending items are resolved (H8)
        var detailBeforeAll = await client.GetFromJsonAsync<DocumentDetailDto>($"/api/knowledge/documents/{docId}");
        Assert.NotNull(detailBeforeAll);
        Assert.Equal("NeedsReview", detailBeforeAll.Status);

        while (true)
        {
            Guid? remainingReviewId;
            using (var scope = factory.Services.CreateScope())
            {
                var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
                await using var conn = await connFactory.OpenConnectionAsync();
                remainingReviewId = await conn.ExecuteScalarAsync<Guid?>(
                    "SELECT id FROM knowledge.review_items WHERE document_id = @id AND status = 'Pending' LIMIT 1;",
                    new { id = docId });
            }

            if (!remainingReviewId.HasValue)
                break;

            using var resp2 = await client.PostAsJsonAsync(
                $"/api/review/items/{remainingReviewId.Value}/decision",
                new { decision = ReviewDecision.Accept, decisionNote = "Confirmed" });
            Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        }

        // Verify document is now Indexed, Current, metadata=B, chunks rebuilt with Rev B
        var detail = await client.GetFromJsonAsync<DocumentDetailDto>($"/api/knowledge/documents/{docId}");
        Assert.NotNull(detail);
        Assert.Equal("Indexed", detail.Status);
        Assert.True(detail.IsCurrentRevision);
        Assert.Equal("B", detail.Metadata["revision"]);
        var revField = detail.ExtractedFields.Single(f => f.FieldName == "revision");
        Assert.True(revField.IsHumanCorrected);
        Assert.Equal("user:doccontrol-1", revField.CorrectedBy);
        Assert.True(revField.Version >= 2);

        // Reprocess from blob store and verify human correction survives
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            var doc = await docRepo.GetAsync(docId);
            await svc.ReprocessFromBlobAsync(doc!, new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]));
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        var afterReprocess = await client.GetFromJsonAsync<DocumentDetailDto>($"/api/knowledge/documents/{docId}");
        Assert.NotNull(afterReprocess);
        Assert.Equal("B", afterReprocess.Metadata["revision"]);
        Assert.True(afterReprocess.ExtractedFields.Single(f => f.FieldName == "revision").IsHumanCorrected);
    }

    [Fact]
    public async Task Us4Filter_DrawingTypeAndPumpSkidP101_ReturnsOnlyCurrentP101Drawings()
    {
        var corpusDir = Path.Combine(_tempRoot, "us4");
        var manifest = new CorpusGeneratorRunner().Generate(new CorpusGeneratorOptions { OutputPath = corpusDir, Seed = 42 });

        var sourceName = $"src-{Guid.NewGuid():N}";
        using var factory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>());
        using var client = CreateDocControllerClient(factory);

        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var desc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);
            await uow.BeginAsync();
            foreach (var entry in manifest.Files)
            {
                var path = Path.Combine(corpusDir, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                await svc.IngestFileAsync(new IngestFileItem(entry.RelativePath, Path.GetFileName(path), () => File.OpenRead(path)), desc);
            }
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        var result = await client.GetFromJsonAsync<PagedResult<DocumentSummaryDto>>(
            $"/api/knowledge/documents?source={Uri.EscapeDataString(sourceName)}&documentType=Drawing&metadataKey=equipment_tag&metadataValue=P-101");

        Assert.NotNull(result);
        Assert.NotEmpty(result.Items);
        Assert.All(result.Items, item => Assert.Equal("Drawing", item.DocumentType));
        // 1234-ME-DWG-001 has revs A, B, C -> only 1 current (Rev C), plus 1234-PI-DWG-002 (rev 02) and 1234-ME-DWG-004 (rev AA) = 3 current P-101 drawings
        Assert.Equal(3, result.TotalCount);
    }

    [Fact]
    public async Task ForbiddenAclField_InReviewDecision_Returns400AndLeavesItemPending()
    {
        var corpusDir = Path.Combine(_tempRoot, "forbidden-field");
        Directory.CreateDirectory(corpusDir);

        var dwgGen = new DrawingPdfGenerator();
        var dwgPath = Path.Combine(corpusDir, "dwg.pdf");
        await File.WriteAllBytesAsync(dwgPath, dwgGen.Generate(
            TitleBlockTemplateSpec.IsoA3Standard,
            new Dictionary<string, string> { ["drawing_number"] = $"4444-ME-DWG-{Random.Shared.Next(100, 999)}", ["revision"] = "BAD-REV", ["drawing_title"] = "Forbidden Field Test" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-01 | Init | J.S."]));

        var sourceName = $"src-{Guid.NewGuid():N}";
        using var factory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>());
        using var client = CreateDocControllerClient(factory);

        Guid reviewId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            var res = await svc.IngestFileAsync(
                new IngestFileItem("dwg.pdf", "dwg.pdf", () => File.OpenRead(dwgPath)),
                new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]));
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            reviewId = await conn.ExecuteScalarAsync<Guid>("SELECT id FROM knowledge.review_items WHERE document_id = @id;", new { id = res.DocumentId!.Value });
        }

        using var resp = await client.PostAsJsonAsync(
            $"/api/review/items/{reviewId}/decision",
            new { decision = ReviewDecision.Correct, correctedValue = "[\"public\"]", fieldName = "allowed_principals" });
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            var status = await conn.ExecuteScalarAsync<string>("SELECT status FROM knowledge.review_items WHERE id = @id;", new { id = reviewId });
            Assert.Equal("Pending", status);
        }
    }

    [Fact]
    public async Task IdentityFieldCorrection_MovesDocToNewGroup_AndRecomputesOldGroup()
    {
        var corpusDir = Path.Combine(_tempRoot, "move-group");
        Directory.CreateDirectory(corpusDir);

        var dwgGen = new DrawingPdfGenerator();
        var oldKey = $"1111-ME-DWG-{Random.Shared.Next(100, 999)}";
        var newKey = $"2222-ME-DWG-{Random.Shared.Next(100, 999)}";
        var pathA = Path.Combine(corpusDir, "rev-A.pdf");
        var pathB = Path.Combine(corpusDir, "rev-B.pdf");

        await File.WriteAllBytesAsync(pathA, dwgGen.Generate(
            TitleBlockTemplateSpec.IsoA3Standard,
            new Dictionary<string, string> { ["drawing_number"] = oldKey, ["revision"] = "A", ["drawing_title"] = "Doc A" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["A | 2026-01-01 | Init | J.S."]));

        // Rev B is current in oldKey, but missing drawing_title so it has a Pending review item
        await File.WriteAllBytesAsync(pathB, dwgGen.Generate(
            TitleBlockTemplateSpec.IsoA3Standard,
            new Dictionary<string, string> { ["drawing_number"] = oldKey, ["revision"] = "B" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["B | 2026-01-02 | Rev B | J.S."]));

        var sourceName = $"src-{Guid.NewGuid():N}";
        using var factory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>());
        using var client = CreateDocControllerClient(factory);

        Guid docAId;
        Guid docBId;
        Guid reviewId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var desc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);
            await uow.BeginAsync();
            docAId = (await svc.IngestFileAsync(new IngestFileItem("a.pdf", "rev-A.pdf", () => File.OpenRead(pathA)), desc)).DocumentId!.Value;
            docBId = (await svc.IngestFileAsync(new IngestFileItem("b.pdf", "rev-B.pdf", () => File.OpenRead(pathB)), desc)).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            reviewId = await conn.ExecuteScalarAsync<Guid>("SELECT id FROM knowledge.review_items WHERE document_id = @id;", new { id = docBId });
        }

        // Correct drawing_number on docB from oldKey -> newKey
        using var resp = await client.PostAsJsonAsync(
            $"/api/review/items/{reviewId}/decision",
            new { decision = ReviewDecision.Correct, correctedValue = newKey, fieldName = "drawing_number" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using (var scope = factory.Services.CreateScope())
        {
            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();

            var oldGroupCurrent = await conn.ExecuteScalarAsync<Guid?>(
                "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = @k;",
                new { k = $"DRAWING:{oldKey}" });
            var newGroupCurrent = await conn.ExecuteScalarAsync<Guid?>(
                "SELECT current_document_id FROM knowledge.revision_groups WHERE identity_key = @k;",
                new { k = $"DRAWING:{newKey}" });

            Assert.Equal(docAId, oldGroupCurrent);
            Assert.Equal(docBId, newGroupCurrent);

            var docACurrent = await conn.ExecuteScalarAsync<bool>("SELECT is_current_revision FROM knowledge.documents WHERE id = @id;", new { id = docAId });
            var chunkACurrent = await conn.ExecuteScalarAsync<bool>("SELECT bool_and(is_current_revision) FROM retrieval.chunks WHERE document_id = @id;", new { id = docAId });
            Assert.True(docACurrent);
            Assert.True(chunkACurrent);
        }
    }

    [Fact]
    public async Task SubmitReviewDecision_RejectsOmittedOrUndefinedDecision_With400_AndLeavesItemPending()
    {
        var corpusDir = Path.Combine(_tempRoot, "invalid-review-decision");
        Directory.CreateDirectory(corpusDir);

        var dwgGen = new DrawingPdfGenerator();
        var dwgPath = Path.Combine(corpusDir, "dwg.pdf");
        await File.WriteAllBytesAsync(dwgPath, dwgGen.Generate(
            TitleBlockTemplateSpec.IsoA3Standard,
            new Dictionary<string, string> { ["drawing_number"] = $"4444-ME-DWG-{Random.Shared.Next(100, 999)}", ["revision"] = "BAD-REV", ["drawing_title"] = "Invalid Enum Test" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-01 | Init | J.S."]));

        var sourceName = $"src-{Guid.NewGuid():N}";
        using var factory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>());
        using var client = CreateDocControllerClient(factory);

        Guid reviewId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            var docId = (await svc.IngestFileAsync(
                new IngestFileItem("dwg.pdf", "dwg.pdf", () => File.OpenRead(dwgPath)),
                new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]))).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            reviewId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM knowledge.review_items WHERE document_id = @id LIMIT 1;",
                new { id = docId });
        }

        foreach (var rawJson in new[] { "{}", """{"decision":null}""", """{"decision":99}""" })
        {
            using var content = new StringContent(rawJson, System.Text.Encoding.UTF8, "application/json");
            using var resp = await client.PostAsync($"/api/review/items/{reviewId}/decision", content);
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        }

        // Handler also fails closed when invoked directly via Mediator with an undefined enum value.
        using (var scope = factory.Services.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<Mediator.IMediator>();
            var handlerResult = await mediator.Send(new SubmitReviewDecisionCommand(
                reviewId,
                (ReviewDecision)99,
                "user:doccontrol-1",
                null,
                null,
                null,
                ["group:engineering"]));
            Assert.True(handlerResult.IsFailure);
            Assert.Equal("ReviewItem.InvalidDecision", handlerResult.Error.Code);

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            var status = await conn.ExecuteScalarAsync<string>(
                "SELECT status FROM knowledge.review_items WHERE id = @id;",
                new { id = reviewId });
            Assert.Equal("Pending", status);
        }
    }

    [Fact]
    public async Task SubmitReviewDecision_WhenProjectionWriterThrows_RollsBackReviewItemFieldAndChunks()
    {
        var corpusDir = Path.Combine(_tempRoot, "rollback-decision");
        Directory.CreateDirectory(corpusDir);

        var dwgGen = new DrawingPdfGenerator();
        var dwgPath = Path.Combine(corpusDir, "dwg.pdf");
        await File.WriteAllBytesAsync(dwgPath, dwgGen.Generate(
            TitleBlockTemplateSpec.IsoA3Standard,
            new Dictionary<string, string> { ["drawing_number"] = $"3333-ME-DWG-{Random.Shared.Next(100, 999)}", ["revision"] = "BAD-REV", ["drawing_title"] = "Rollback Decision Test" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-01 | Init | J.S."]));

        var sourceName = $"src-{Guid.NewGuid():N}";
        Guid docId;
        Guid reviewId;
        string? originalChunkContent;

        using (var seedFactory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>()))
        {
            using var scope = seedFactory.Services.CreateScope();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            docId = (await svc.IngestFileAsync(
                new IngestFileItem("dwg.pdf", "dwg.pdf", () => File.OpenRead(dwgPath)),
                new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]))).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            reviewId = await conn.ExecuteScalarAsync<Guid>("SELECT id FROM knowledge.review_items WHERE document_id = @id AND field_name = 'revision';", new { id = docId });
            originalChunkContent = await conn.ExecuteScalarAsync<string>("SELECT content FROM retrieval.chunks WHERE document_id = @id ORDER BY ordinal LIMIT 1;", new { id = docId });
        }

        // Now send decision against a factory whose IRetrievalProjectionWriter throws
        using var throwingFactory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>(), throwOnProjectionWrite: true);
        using var client = CreateDocControllerClient(throwingFactory);

        using var resp = await client.PostAsJsonAsync(
            $"/api/review/items/{reviewId}/decision",
            new { decision = ReviewDecision.Correct, correctedValue = "B", fieldName = "revision" });
        Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);

        using (var scope = throwingFactory.Services.CreateScope())
        {
            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();

            var status = await conn.ExecuteScalarAsync<string>("SELECT status FROM knowledge.review_items WHERE id = @id;", new { id = reviewId });
            var revVal = await conn.ExecuteScalarAsync<string>("SELECT value FROM knowledge.extracted_fields WHERE document_id = @id AND field_name = 'revision';", new { id = docId });
            var chunkContent = await conn.ExecuteScalarAsync<string>("SELECT content FROM retrieval.chunks WHERE document_id = @id ORDER BY ordinal LIMIT 1;", new { id = docId });

            Assert.Equal("Pending", status);
            Assert.Equal("BAD-REV", revVal);
            Assert.Equal(originalChunkContent, chunkContent);
        }
    }

    [Fact]
    public async Task Reprocess_TightenedAclOnUnsupportedAndNeedsOcrDocs_AppliesNewAclAndBlocksOldPrincipalDownload()
    {
        var corpusDir = Path.Combine(_tempRoot, "tighten-acl");
        Directory.CreateDirectory(corpusDir);

        var binPath = Path.Combine(corpusDir, "unknown.bin");
        await File.WriteAllBytesAsync(binPath, [0x01, 0x02, 0x03, 0x04]);

        // Blank PDF with no extractable text -> NeedsOcr
        var ocrPdfPath = Path.Combine(corpusDir, "scanned.pdf");
        var pdfBuilder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder { IncludeDocumentInformation = false };
        pdfBuilder.AddPage(595, 842);
        await File.WriteAllBytesAsync(ocrPdfPath, pdfBuilder.Build());

        var sourceName = $"src-acl-{Guid.NewGuid():N}";
        using var factory = CreateConfiguredFactory(["group:engineering"], new Dictionary<string, string?>());
        using var client = CreateDocControllerClient(factory);

        Guid unsupportedId;
        Guid needsOcrId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var initialDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["group:engineering"]);
            await uow.BeginAsync();
            await svc.IngestFileAsync(new IngestFileItem("unknown.bin", "unknown.bin", () => File.OpenRead(binPath)), initialDesc);
            await svc.IngestFileAsync(new IngestFileItem("scanned.pdf", "scanned.pdf", () => File.OpenRead(ocrPdfPath)), initialDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            unsupportedId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM knowledge.documents WHERE source = @s AND external_id = 'unknown.bin';",
                new { s = sourceName });
            needsOcrId = await conn.ExecuteScalarAsync<Guid>(
                "SELECT id FROM knowledge.documents WHERE source = @s AND external_id = 'scanned.pdf';",
                new { s = sourceName });
        }

        // Reprocess both with tightened ACL: group:engineering -> role:executive
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var tightenedDesc = new IngestionSourceDescriptor(sourceName, KnowledgeSourceKind.Document, corpusDir, "docs", ["role:executive"]);

            await uow.BeginAsync();
            var d1 = await docRepo.GetAsync(unsupportedId);
            var d2 = await docRepo.GetAsync(needsOcrId);
            await svc.ReprocessFromBlobAsync(d1!, tightenedDesc);
            await svc.ReprocessFromBlobAsync(d2!, tightenedDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();

            var connFactory = scope.ServiceProvider.GetRequiredService<IDbConnectionFactory>();
            await using var conn = await connFactory.OpenConnectionAsync();
            var acl1 = await conn.ExecuteScalarAsync<string[]>("SELECT allowed_principals FROM knowledge.documents WHERE id = @id;", new { id = unsupportedId });
            var acl2 = await conn.ExecuteScalarAsync<string[]>("SELECT allowed_principals FROM knowledge.documents WHERE id = @id;", new { id = needsOcrId });
            Assert.Equal(["role:executive"], acl1!);
            Assert.Equal(["role:executive"], acl2!);
        }

        // Old principal (group:engineering) must get 404 on download for BOTH
        using var dl1 = await client.GetAsync($"/api/knowledge/documents/{unsupportedId}/download");
        using var dl2 = await client.GetAsync($"/api/knowledge/documents/{needsOcrId}/download");
        Assert.Equal(HttpStatusCode.NotFound, dl1.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, dl2.StatusCode);
    }

    private WebApplicationFactory<Program> CreateConfiguredFactory(
        string[] principals,
        Dictionary<string, string?> extraConfig,
        bool throwOnProjectionWrite = false)
    {
        _ = principals;
        var blobDir = Path.Combine(_tempRoot, "blobs");
        Directory.CreateDirectory(blobDir);

        var settings = new Dictionary<string, string?>(extraConfig)
        {
            ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
            ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
            ["Hemou:BlobStore:LocalRootPath"] = blobDir,
            ["Hemou:Ingestion:EnableWorker"] = "false"
        };

        var baseFactory = new HemouApiFactory();
        var unitVector = Enumerable.Repeat(0.1f, 1024).ToArray();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) => Task.FromResult(
            new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVector)).ToList()));
        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(settings));
            if (throwOnProjectionWrite)
            {
                b.ConfigureServices(services =>
                {
                    services.RemoveAll<IRetrievalProjectionWriter>();
                    services.AddScoped<IRetrievalProjectionWriter, ThrowingProjectionWriter>();
                });
            }
        });
    }

    private static HttpClient CreateDocControllerClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("doccontrol-1", ["DocumentController"], ["engineering"]));
        return client;
    }

    private sealed class ThrowingProjectionWriter : IRetrievalProjectionWriter
    {
        public Task ReplaceDocumentChunksAsync(
            Guid documentId,
            IReadOnlyList<ChunkProjectionInput> chunks,
            IReadOnlyCollection<string> allowedPrincipals,
            string profileName,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Simulated projection failure during review decision.");

        public Task UpdateDocumentAclAsync(Guid documentId, IReadOnlyCollection<string> allowedPrincipals, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpdateRevisionStatusAsync(IReadOnlyCollection<Guid> documentIds, bool isCurrentRevision, string? documentType = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteDocumentChunksAsync(Guid documentId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UpsertDocumentMetadataAsync(DocumentMetadataProjectionInput metadata, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task DeleteDocumentMetadataAsync(Guid documentId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
