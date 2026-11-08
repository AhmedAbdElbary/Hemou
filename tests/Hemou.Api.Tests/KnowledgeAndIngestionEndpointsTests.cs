using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Knowledge;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Hemou.SharedKernel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class KnowledgeAndIngestionEndpointsTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-api-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }

    [Theory]
    [InlineData("POST", "/api/ingestion/jobs")]
    [InlineData("GET", "/api/ingestion/jobs")]
    [InlineData("GET", "/api/ingestion/jobs/00000000-0000-0000-0000-000000000001")]
    [InlineData("POST", "/api/knowledge/documents/reprocess")]
    [InlineData("GET", "/api/knowledge/documents")]
    [InlineData("GET", "/api/knowledge/documents/00000000-0000-0000-0000-000000000001")]
    [InlineData("GET", "/api/knowledge/documents/00000000-0000-0000-0000-000000000001/download")]
    public async Task GatedEndpoints_WhenFlagFalse_Return404(string method, string path)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
            b.UseSetting("Hemou:Ingestion:EnableAdminEndpoints", "false"));
        using var client = factory.CreateClient();

        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "POST")
            request.Content = JsonContent.Create(new { source = "docs-dev" });

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void EnableAdminEndpointsTrue_OutsideDevelopment_FailsFastAtStartup()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "false");
            builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            builder.UseSetting("Hemou:Ingestion:EnableAdminEndpoints", "true");
        });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("EnableAdminEndpoints", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostIngestionJob_DuplicateActiveJob_Returns409ConflictProblemDetails()
    {
        var sourceName = $"api-src-{Guid.NewGuid():N}";
        var sourceDir = Path.Combine(_tempRoot, "src");
        Directory.CreateDirectory(sourceDir);

        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureDbFactory(baseFactory, sourceName, sourceDir, ["group:engineering"]);
        using var client = factory.CreateClient();

        using var first = await client.PostAsJsonAsync("/api/ingestion/jobs", new { source = sourceName });
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        using var second = await client.PostAsJsonAsync("/api/ingestion/jobs", new { source = sourceName });
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task DocumentLibraryAndDownload_EnforcesAclAndStreamsWithSafeHeaders()
    {
        var sourceName = $"lib-src-{Guid.NewGuid():N}";
        var sourceDir = Path.Combine(_tempRoot, "lib");
        Directory.CreateDirectory(sourceDir);

        var fileBytes = Encoding.UTF8.GetBytes("# Piping Spec\nHydrostatic test 12.75 bar.");
        Guid docId;

        using (var baseFactory = new HemouApiFactory())
        using (var factory = ConfigureDbFactory(baseFactory, sourceName, sourceDir, ["group:engineering"]))
        {
            using (var scope = factory.Services.CreateScope())
            {
                var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
                var blobRepo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
                var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
                var db = scope.ServiceProvider.GetRequiredService<HemouWriteDbContext>();

                var blobDesc = await blobStore.PutAsync(new MemoryStream(fileBytes));
                if (await blobRepo.GetAsync(blobDesc.Hash) is null)
                {
                    blobRepo.Add(StoredBlob.Create(blobDesc.Hash, blobDesc.Size, MimeType.Parse("text/markdown")));
                }

                docId = Guid.NewGuid();
                var doc = Document.StoreAtL0(
                    docId,
                    sourceName,
                    "piping.md",
                    "Piping Spec",
                    "piping.md",
                    ".md",
                    "text/markdown",
                    MimeType.Parse("text/markdown"),
                    blobDesc.Size,
                    blobDesc.Hash,
                    ContentHash.Parse(blobDesc.Hash.Value),
                    AccessControlList.Create([new Principal(PrincipalKind.Group, "engineering")]));
                docRepo.Add(doc);
                await db.SaveChangesAsync();
            }

            using var client = factory.CreateClient();

            // Authorized caller sees document in list, detail, and download
            using var listResp = await client.GetAsync($"/api/knowledge/documents?source={sourceName}");
            Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
            using var listJson = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync());
            Assert.Equal(1, listJson.RootElement.GetProperty("totalCount").GetInt32());

            using var detailResp = await client.GetAsync($"/api/knowledge/documents/{docId}");
            Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);

            using var dlResp = await client.GetAsync($"/api/knowledge/documents/{docId}/download");
            Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
            Assert.Equal("text/markdown", dlResp.Content.Headers.ContentType?.MediaType);
            Assert.Contains("attachment", dlResp.Content.Headers.ContentDisposition?.ToString());
            Assert.Equal("nosniff", dlResp.Headers.GetValues("X-Content-Type-Options").Single());
            var downloaded = await dlResp.Content.ReadAsByteArrayAsync();
            Assert.Equal(fileBytes, downloaded);
        }

        // Empty DevelopmentPrincipals -> deny-by-default: list empty, detail 404, download 404
        using var emptyBaseFactory = new HemouApiFactory();
        using var emptyPrincipalFactory = ConfigureDbFactory(emptyBaseFactory, sourceName, sourceDir, []);
        using var unauthClient = emptyPrincipalFactory.CreateClient();

        using var unauthList = await unauthClient.GetAsync($"/api/knowledge/documents?source={sourceName}");
        Assert.Equal(HttpStatusCode.OK, unauthList.StatusCode);
        using var unauthJson = JsonDocument.Parse(await unauthList.Content.ReadAsStringAsync());
        Assert.Equal(0, unauthJson.RootElement.GetProperty("totalCount").GetInt32());

        using var unauthDetail = await unauthClient.GetAsync($"/api/knowledge/documents/{docId}");
        Assert.Equal(HttpStatusCode.NotFound, unauthDetail.StatusCode);

        using var unauthDl = await unauthClient.GetAsync($"/api/knowledge/documents/{docId}/download");
        Assert.Equal(HttpStatusCode.NotFound, unauthDl.StatusCode);
    }

    [Fact]
    public async Task SystemHealth_AiFailing_Returns200Degraded_WithNoSecrets()
    {
        var sourceName = $"health-src-{Guid.NewGuid():N}";
        var sourceDir = Path.Combine(_tempRoot, "health");
        Directory.CreateDirectory(sourceDir);

        using var baseFactory = new HemouApiFactory();
        baseFactory.EmbeddingGenerator.GenerateHandler = (_, _, _) =>
            throw new HttpRequestException("Connection refused to http://127.0.0.1:11434");

        using var factory = ConfigureDbFactory(baseFactory, sourceName, sourceDir, ["group:engineering"]);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("Degraded", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal("Degraded", doc.RootElement.GetProperty("components").GetProperty("ai").GetProperty("status").GetString());
        Assert.DoesNotContain("11434", body, StringComparison.Ordinal);
        Assert.DoesNotContain("hemou_test_pw", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SystemHealth_DatabaseUnreachable_Returns503Unhealthy_WithNoSecrets()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", "Host=127.0.0.1;Port=1;Database=nope;Username=bad;Password=secret_pw;Timeout=1");
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "false");
            b.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            b.UseSetting("Hemou:Health:DatabaseTimeoutSeconds", "2");
        });
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        using var doc = JsonDocument.Parse(body);
        Assert.Equal("Unhealthy", doc.RootElement.GetProperty("status").GetString());
        Assert.DoesNotContain("secret_pw", body, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> ConfigureDbFactory(
        HemouApiFactory baseFactory,
        string sourceName,
        string sourceDir,
        string[] devPrincipals)
    {
        var blobDir = Path.Combine(_tempRoot, "blobs");
        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", blobDir);
            b.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            b.UseSetting("Hemou:Ingestion:EnableAdminEndpoints", "true");
            b.UseSetting("Hemou:Ingestion:Sources:0:Name", sourceName);
            b.UseSetting("Hemou:Ingestion:Sources:0:Kind", "LocalFolder");
            b.UseSetting("Hemou:Ingestion:Sources:0:RootPath", sourceDir);
            b.UseSetting("Hemou:Ingestion:Sources:0:IndexProfile", "docs");
            b.UseSetting("Hemou:Ingestion:Sources:0:AllowedPrincipals:0", "group:engineering");

            b.ConfigureAppConfiguration((_, config) =>
            {
                var overrides = new Dictionary<string, string?>();
                if (devPrincipals.Length == 0)
                {
                    overrides["Hemou:Ingestion:DevelopmentPrincipals:0"] = null;
                }
                else
                {
                    for (var i = 0; i < devPrincipals.Length; i++)
                        overrides[$"Hemou:Ingestion:DevelopmentPrincipals:{i}"] = devPrincipals[i];
                }
                config.AddInMemoryCollection(overrides);
            });
        });
    }
}
