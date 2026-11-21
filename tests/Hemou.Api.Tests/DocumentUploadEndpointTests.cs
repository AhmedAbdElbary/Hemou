using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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
