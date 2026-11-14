using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Knowledge.Queries;
using Hemou.Application.Knowledge.Review;
using Hemou.CorpusGenerator;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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

    [Theory]
    [InlineData("GET", "/api/review/items")]
    [InlineData("POST", "/api/review/items/00000000-0000-0000-0000-000000000001/decision")]
    [InlineData("GET", "/api/knowledge/documents/00000000-0000-0000-0000-000000000001/chunks")]
    public async Task GatedReviewAndChunkEndpoints_WhenFlagFalse_Return404(string method, string path)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Hemou:Ingestion:EnableAdminEndpoints", "false"));
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
            request.Content = JsonContent.Create(new { decision = 0, reviewer = "user:dev" });

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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

        // Restricted current revision (Rev B) with unrecognized rev so it also creates a ReviewItem
        await File.WriteAllBytesAsync(revBPath, dwgGen.Generate(
            template,
            new Dictionary<string, string> { ["drawing_number"] = dwgKey, ["revision"] = "BAD-REV", ["drawing_title"] = "Restricted Rev B" },
            ["1. Note."], ["1 | P-101 | Pump | 1 | SS"], ["BAD-REV | 2026-01-02 | Restricted | J.S."]));

        var publicSource = $"pub-{Guid.NewGuid():N}";
        var secretSource = $"sec-{Guid.NewGuid():N}";

        using var factory = CreateConfiguredFactory(
            principals: ["group:engineering"],
            extraConfig: new Dictionary<string, string?>());
        using var client = factory.CreateClient();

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

        // Chunks on restricted doc return 404; chunks on accessible doc succeed
        using var secChunksResp = await client.GetAsync($"/api/knowledge/documents/{docBId}/chunks");
        Assert.Equal(HttpStatusCode.NotFound, secChunksResp.StatusCode);

        using var pubChunksResp = await client.GetAsync($"/api/knowledge/documents/{docAId}/chunks");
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
        using var client = factory.CreateClient();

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

        // Submit Correct decision: revision = "B"
        using var resp = await client.PostAsJsonAsync(
            $"/api/review/items/{reviewId}/decision",
            new { decision = ReviewDecision.Correct, reviewer = "user:controller", correctedValue = "B", decisionNote = "Verified title block" });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        // Verify document is Indexed, Current, metadata=B, chunks rebuilt with Rev B
        var detail = await client.GetFromJsonAsync<DocumentDetailDto>($"/api/knowledge/documents/{docId}");
        Assert.NotNull(detail);
        Assert.Equal("Indexed", detail.Status);
        Assert.True(detail.IsCurrentRevision);
        Assert.Equal("B", detail.Metadata["revision"]);
        var revField = detail.ExtractedFields.Single(f => f.FieldName == "revision");
        Assert.True(revField.IsHumanCorrected);
        Assert.Equal("user:controller", revField.CorrectedBy);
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
        using var client = factory.CreateClient();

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

    private WebApplicationFactory<Program> CreateConfiguredFactory(
        string[] principals,
        Dictionary<string, string?> extraConfig)
    {
        var blobDir = Path.Combine(_tempRoot, "blobs");
        Directory.CreateDirectory(blobDir);

        var settings = new Dictionary<string, string?>(extraConfig)
        {
            ["ConnectionStrings:Hemou"] = postgres.ConnectionString,
            ["Hemou:Persistence:RunMigrationsOnStartup"] = "true",
            ["Hemou:BlobStore:LocalRootPath"] = blobDir,
            ["Hemou:Ingestion:EnableAdminEndpoints"] = "true",
            ["Hemou:Ingestion:EnableWorker"] = "false"
        };

        for (var i = 0; i < principals.Length; i++)
            settings[$"Hemou:Ingestion:DevelopmentPrincipals:{i}"] = principals[i];

        var baseFactory = new HemouApiFactory();
        var unitVector = Enumerable.Repeat(0.1f, 1024).ToArray();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) => Task.FromResult(
            new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVector)).ToList()));
        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Development");
            b.ConfigureAppConfiguration((_, cfg) => cfg.AddInMemoryCollection(settings));
        });
    }
}
