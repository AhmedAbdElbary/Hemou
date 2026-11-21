using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Knowledge.Ingestion;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class DocumentUploadEndpointTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-upload-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Fact]
    public async Task Upload_AsReader_Returns403Forbidden()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureUploadFactory(baseFactory, maxUploadBytes: 1024 * 1024);
        using var client = CreateClient(factory, "reader-1", ["Reader"]);

        using var form = CreateMultipartFile("spec.md", "text/markdown", Encoding.UTF8.GetBytes("# Hello"));
        using var resp = await client.PostAsync("/api/ingestion/uploads", form);

        Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
    }

    [Fact]
    public async Task Upload_ValidMarkdown_AsDocumentController_Returns202WithTypeFeedback_AndEnforcesJobOwnership()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureUploadFactory(baseFactory, maxUploadBytes: 1024 * 1024);
        using var docCtrlClient = CreateClient(factory, "docctrl-creator", ["DocumentController"], ["engineering"]);

        using var form = CreateMultipartFile("pump-spec.md", "text/markdown", Encoding.UTF8.GetBytes("# Pump P-101\nRated flow 120 m3/h."));
        using var resp = await docCtrlClient.PostAsync("/api/ingestion/uploads", form);

        Assert.Equal(HttpStatusCode.Accepted, resp.StatusCode);
        using var json = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var jobId = json.RootElement.GetProperty("jobId").GetGuid();
        var docId = json.RootElement.GetProperty("documentId").GetGuid();
        Assert.NotEqual(Guid.Empty, jobId);
        Assert.NotEqual(Guid.Empty, docId);
        Assert.Equal("text/plain", json.RootElement.GetProperty("detectedMimeType").GetString());
        Assert.Equal("markdown", json.RootElement.GetProperty("detectedFormat").GetString());

        // Creator can poll own upload job
        using var creatorJobResp = await docCtrlClient.GetAsync($"/api/ingestion/jobs/{jobId}");
        Assert.Equal(HttpStatusCode.OK, creatorJobResp.StatusCode);

        // Admin can poll any upload job
        using var adminClient = CreateClient(factory, "admin-1", ["Admin"]);
        using var adminJobResp = await adminClient.GetAsync($"/api/ingestion/jobs/{jobId}");
        Assert.Equal(HttpStatusCode.OK, adminJobResp.StatusCode);

        // Another user gets 403
        using var otherClient = CreateClient(factory, "other-docctrl", ["DocumentController"]);
        using var otherJobResp = await otherClient.GetAsync($"/api/ingestion/jobs/{jobId}");
        Assert.Equal(HttpStatusCode.Forbidden, otherJobResp.StatusCode);
    }

    [Fact]
    public async Task Upload_SpoofedPdfExtension_Returns415UnsupportedMediaType()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureUploadFactory(baseFactory, maxUploadBytes: 1024 * 1024);
        using var client = CreateClient(factory, "docctrl-1", ["DocumentController"]);

        // Plain text disguised as .pdf
        using var form = CreateMultipartFile("fake.pdf", "application/pdf", Encoding.UTF8.GetBytes("Not actually a PDF header"));
        using var resp = await client.PostAsync("/api/ingestion/uploads", form);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, resp.StatusCode);
    }

    [Fact]
    public async Task Upload_ExceedingMaxUploadBytes_Returns413PayloadTooLarge()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureUploadFactory(baseFactory, maxUploadBytes: 64);
        using var client = CreateClient(factory, "admin-1", ["Admin"]);

        var payload = Encoding.UTF8.GetBytes(new string('A', 256));
        using var form = CreateMultipartFile("oversize.txt", "text/plain", payload);
        using var resp = await client.PostAsync("/api/ingestion/uploads", form);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resp.StatusCode);
    }

    [Fact]
    public async Task AclOverride_SurvivesFullSyncAndReprocess()
    {
        var sourceName = $"acl-persist-{Guid.NewGuid():N}";
        var sourceDir = Path.Combine(_tempRoot, "acl-src");
        Directory.CreateDirectory(sourceDir);
        var filePath = Path.Combine(sourceDir, "valve.md");
        await File.WriteAllTextAsync(filePath, "# Valve V-201\nOperating pressure 16 bar.");

        using var baseFactory = new HemouApiFactory();
        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "blobs-acl"));
            b.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            b.UseSetting("Hemou:Ingestion:Sources:0:Name", sourceName);
            b.UseSetting("Hemou:Ingestion:Sources:0:Kind", "LocalFolder");
            b.UseSetting("Hemou:Ingestion:Sources:0:RootPath", sourceDir);
            b.UseSetting("Hemou:Ingestion:Sources:0:IndexProfile", "docs");
            b.UseSetting("Hemou:Ingestion:Sources:0:AllowedPrincipals:0", "group:engineering");
        });

        Guid docId;
        var descriptor = new IngestionSourceDescriptor(
            sourceName, KnowledgeSourceKind.Document, sourceDir, "docs", ["group:engineering"]);

        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            await uow.BeginAsync();
            docId = (await svc.IngestFileAsync(
                new IngestFileItem("valve.md", "valve.md", () => File.OpenRead(filePath)),
                descriptor)).DocumentId!.Value;
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // Admin overrides ACL to group:restricted-docs only
        using var adminClient = CreateClient(factory, "admin-acl", ["Admin"], ["operations"]);
        using var putResp = await adminClient.PutAsJsonAsync(
            $"/api/knowledge/documents/{docId}/acl",
            new { allowedPrincipals = new[] { "group:restricted-docs" } });
        Assert.Equal(HttpStatusCode.NoContent, putResp.StatusCode);

        // Simulate FullSync and ReprocessFromBlobAsync
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            await uow.BeginAsync();
            await svc.IngestFileAsync(
                new IngestFileItem("valve.md", "valve.md", () => File.OpenRead(filePath)),
                descriptor);
            var doc = await docRepo.GetAsync(docId);
            Assert.NotNull(doc);
            await svc.ReprocessFromBlobAsync(doc, descriptor);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // Engineering reader must still NOT see the document; restricted-docs reader MUST see it
        using var engClient = CreateClient(factory, "eng-reader", ["Reader"], ["engineering"]);
        using var restrictedClient = CreateClient(factory, "rest-reader", ["Reader"], ["restricted-docs"]);
        Assert.Equal(HttpStatusCode.NotFound, (await engClient.GetAsync($"/api/knowledge/documents/{docId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await restrictedClient.GetAsync($"/api/knowledge/documents/{docId}")).StatusCode);
    }

    [Fact]
    public async Task Reprocess_UploadedDocument_QueuesSingleDocumentJob_AndSucceeds()
    {
        using var baseFactory = new HemouApiFactory();
        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = ConfigureUploadFactory(baseFactory, maxUploadBytes: 1024 * 1024);
        using var docCtrlClient = CreateClient(factory, "docctrl-reproc", ["DocumentController"], ["engineering"]);

        using var form = CreateMultipartFile("reproc-upload.md", "text/markdown", Encoding.UTF8.GetBytes("# Upload Reprocess\nTest body."));
        using var uploadResp = await docCtrlClient.PostAsync("/api/ingestion/uploads", form);
        Assert.Equal(HttpStatusCode.Accepted, uploadResp.StatusCode);

        using var adminClient = CreateClient(factory, "admin-reproc", ["Admin"]);
        using var reprocResp = await adminClient.PostAsJsonAsync(
            "/api/knowledge/documents/reprocess",
            new { source = "upload", onlyOutdated = false });
        Assert.Equal(HttpStatusCode.Accepted, reprocResp.StatusCode);

        using var reprocJson = JsonDocument.Parse(await reprocResp.Content.ReadAsStringAsync());
        var jobIds = reprocJson.RootElement.GetProperty("jobIds").EnumerateArray().Select(e => e.GetGuid()).ToArray();
        Assert.NotEmpty(jobIds);

        using var jobResp = await adminClient.GetAsync($"/api/ingestion/jobs/{jobIds[0]}");
        Assert.Equal(HttpStatusCode.OK, jobResp.StatusCode);
        using var jobJson = JsonDocument.Parse(await jobResp.Content.ReadAsStringAsync());
        Assert.Equal("SingleDocument", jobJson.RootElement.GetProperty("kind").GetString());
    }

    private WebApplicationFactory<Program> ConfigureUploadFactory(HemouApiFactory baseFactory, long maxUploadBytes)
    {
        var blobDir = Path.Combine(_tempRoot, "blobs");
        Directory.CreateDirectory(blobDir);
        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", blobDir);
            b.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            b.UseSetting("Hemou:Ingestion:MaxUploadBytes", maxUploadBytes.ToString());
        });
    }

    private static HttpClient CreateClient(
        WebApplicationFactory<Program> factory,
        string subject,
        string[] roles,
        string[]? groups = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken(subject, roles, groups));
        return client;
    }

    private static MultipartFormDataContent CreateMultipartFile(string fileName, string contentType, byte[] bytes)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(content, "file", fileName);
        return form;
    }
}
