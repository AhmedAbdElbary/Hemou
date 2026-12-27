using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Admin;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Knowledge;
using Mediator;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class AdminEndpointsTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-admin-us6-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
    }
    [Theory]
    [InlineData("Reader")]
    [InlineData("Engineer")]
    [InlineData("DocumentController")]
    [InlineData("Approver")]
    public async Task AdminEndpoints_NonAdminRoles_Return403AcrossAllRoutes(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken($"user-{role.ToLowerInvariant()}", [role]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        foreach (var path in new[]
        {
            "/api/admin/sources",
            "/api/admin/jobs",
            "/api/admin/formats",
            "/api/admin/document-types",
            "/api/admin/templates",
            "/api/admin/index-profiles",
            "/api/admin/ai-providers",
            "/api/admin/settings"
        })
        {
            using var getResp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, getResp.StatusCode);
        }

        using var putSource = await client.PutAsJsonAsync("/api/admin/sources/s1", new AdminSourceDto("s1", "Document", ".", "docs", ["group:eng"], true, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.Forbidden, putSource.StatusCode);

        using var retryJob = await client.PostAsync($"/api/admin/jobs/{Guid.NewGuid()}/retry", null);
        Assert.Equal(HttpStatusCode.Forbidden, retryJob.StatusCode);

        using var putFormat = await client.PutAsJsonAsync("/api/admin/formats/f1", new AdminFormatDto("f1", [".txt"], ["text/plain"], true, 1024, "PlainText"));
        Assert.Equal(HttpStatusCode.Forbidden, putFormat.StatusCode);

        using var putDocType = await client.PutAsJsonAsync("/api/admin/document-types/dt1", new AdminDocumentTypeDto("dt1", "desc", [], []));
        Assert.Equal(HttpStatusCode.Forbidden, putDocType.StatusCode);

        using var putTemplate = await client.PutAsJsonAsync("/api/admin/templates/t1", new AdminTemplateDto("t1", "Drawing", ["SIG"], []));
        Assert.Equal(HttpStatusCode.Forbidden, putTemplate.StatusCode);

        using var putProfile = await client.PutAsJsonAsync("/api/admin/index-profiles/p1", new AdminIndexProfileDto("p1", "embed", 1024, "english", 400, 600, 50));
        Assert.Equal(HttpStatusCode.Forbidden, putProfile.StatusCode);

        using var putAi = await client.PutAsJsonAsync("/api/admin/ai-providers/a1", new AdminAiProviderUpsertRequest("Chat", "Ollama", "http://127.0.0.1:11434", "llama3.2:3b", null, null, true));
        Assert.Equal(HttpStatusCode.Forbidden, putAi.StatusCode);

        using var putSettings = await client.PutAsJsonAsync("/api/admin/settings", new AdminSettingsDto(false, ["eng"], 52_428_800, 60, 512, true, 60));
        Assert.Equal(HttpStatusCode.Forbidden, putSettings.StatusCode);

        using var postReprocess = await client.PostAsJsonAsync("/api/admin/reprocess", new AdminReprocessRequest(null, true));
        Assert.Equal(HttpStatusCode.Forbidden, postReprocess.StatusCode);
    }

    [Fact]
    public async Task AdminAiProviders_SentinelSecretNeverAppearsInAnyResponse()
    {
        const string sentinel = "SENTINEL_SECRET_VALUE_NEVER_EXPOSE_99881";
        const string envVarName = "HEMOU_TEST_SENTINEL_SECRET_KEY";
        Environment.SetEnvironmentVariable(envVarName, sentinel);

        try
        {
            using var baseFactory = new HemouApiFactory();
            using var factory = ConfigureFactory(baseFactory);
            using var client = factory.CreateClient();

            var token = TestJwtTokenIssuer.IssueToken("admin-1", ["Admin"]);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            // Raw API key in secretRef must be rejected with 400
            using var badResp = await client.PutAsJsonAsync("/api/admin/ai-providers/aoai-bad",
                new AdminAiProviderUpsertRequest("Chat", "OpenAI", "https://api.openai.com", "gpt-4o-mini", null, "sk-raw-secret-12345", true));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

            // Valid secretRef returns hasSecret=true and NEVER exposes sentinel value
            using var putResp = await client.PutAsJsonAsync("/api/admin/ai-providers/aoai-1",
                new AdminAiProviderUpsertRequest("Chat", "AzureOpenAI", "https://example.openai.azure.com", "gpt-4o-mini", "gpt-4o-mini", $"env:{envVarName}", true, IsExternal: true));
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

            var putRaw = await putResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(sentinel, putRaw, StringComparison.Ordinal);

            var putDto = await putResp.Content.ReadFromJsonAsync<AdminAiProviderDto>();
            Assert.NotNull(putDto);
            Assert.True(putDto.HasSecret);
            Assert.Equal($"env:{envVarName}", putDto.SecretRef);

            using var getResp = await client.GetAsync("/api/admin/ai-providers");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            var getRaw = await getResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(sentinel, getRaw, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVarName, null);
        }
    }

    [Fact]
    public async Task AdminReprocess_Us6_Returns202Accepted_AndValidationRejectsInvalidConfigs()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-1", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Forbidden metadata key rejected
        using var badDocType = await client.PutAsJsonAsync("/api/admin/document-types/custom",
            new AdminDocumentTypeDto("custom", "desc", [], [new AdminFieldSchemaDto("allowed_principals", "String", false, null, false)]));
        Assert.Equal(HttpStatusCode.BadRequest, badDocType.StatusCode);

        // Add custom format via config + trigger US-6 reprocess
        using var putFmt = await client.PutAsJsonAsync("/api/admin/formats/cad-notes",
            new AdminFormatDto("cad-notes", [".cadn"], ["text/plain"], true, 1048576, "PlainText"));
        Assert.Equal(HttpStatusCode.OK, putFmt.StatusCode);

        // Reject unknown parser, duplicate extension, invalid regex, and mismatched embedding dimensions
        using var badParser = await client.PutAsJsonAsync("/api/admin/formats/bad-p",
            new AdminFormatDto("bad-p", [".badp"], ["text/plain"], true, 1024, "DoesNotExistParser"));
        Assert.Equal(HttpStatusCode.BadRequest, badParser.StatusCode);

        using var dupExt = await client.PutAsJsonAsync("/api/admin/formats/dup-cad",
            new AdminFormatDto("dup-cad", [".cadn"], ["text/plain"], true, 1024, "PlainText"));
        Assert.Equal(HttpStatusCode.BadRequest, dupExt.StatusCode);

        using var badRegex = await client.PutAsJsonAsync("/api/admin/document-types/bad-rx",
            new AdminDocumentTypeDto("bad-rx", "desc", [], [new AdminFieldSchemaDto("code", "String", false, "[unclosed", false)]));
        Assert.Equal(HttpStatusCode.BadRequest, badRegex.StatusCode);

        using var badDim = await client.PutAsJsonAsync("/api/admin/index-profiles/bad-prof",
            new AdminIndexProfileDto("bad-prof", "qwen3-embedding:0.6b", 512, "english", 400, 600, 50));
        Assert.Equal(HttpStatusCode.BadRequest, badDim.StatusCode);

        using var reprocessResp = await client.PostAsJsonAsync("/api/admin/reprocess", new AdminReprocessRequest(null, true));
        Assert.Equal(HttpStatusCode.Accepted, reprocessResp.StatusCode);
        var reprocessBody = await reprocessResp.Content.ReadAsStringAsync();
        Assert.NotNull(reprocessBody);
    }

    [Fact]
    public async Task AdminUs6_UploadUnsupportedLog_AddFormatAndDocType_Reprocess_BecomesIndexedSearchableAndClassified()
    {
        var docsDir = Path.Combine(_tempRoot, "docs");
        Directory.CreateDirectory(docsDir);
        var logFile = Path.Combine(docsDir, "pump-909.log");
        File.WriteAllText(logFile, "ALARM-LOG: Centrifugal pump P-909 bearing overtemp 95C.");

        using var baseFactory = new HemouApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            builder.UseSetting("Hemou:BlobStore:LocalRootPath", Path.Combine(_tempRoot, "blobs"));
            builder.ConfigureServices(services =>
            {
                var fakeEmbedder = new FakeEmbeddingGenerator
                {
                    GenerateHandler = (values, _, _) =>
                    {
                        var results = new GeneratedEmbeddings<Embedding<float>>();
                        foreach (var _ in values)
                        {
                            var vec = new float[1024];
                            vec[0] = 1.0f;
                            results.Add(new Embedding<float>(vec));
                        }
                        return Task.FromResult(results);
                    }
                };
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbedder);
            });
        });

        using var client = factory.CreateClient();
        var token = TestJwtTokenIssuer.IssueToken("admin-us6", ["Admin"], ["engineering"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Admin creates source pointing to temp folder containing .log file -> ingest -> Unsupported at L0
        using var putSrc = await client.PutAsJsonAsync("/api/admin/sources/us6-src",
            new AdminSourceDto("us6-src", "Document", docsDir, "docs", ["group:engineering"], true, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, putSrc.StatusCode);

        Guid docId;
        using (var scope = factory.Services.CreateScope())
        {
            var sourceRegistry = scope.ServiceProvider.GetRequiredService<IIngestionSourceRegistry>();
            var srcDesc = sourceRegistry.Get("us6-src");
            Assert.NotNull(srcDesc);

            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            await uow.BeginAsync();
            await svc.IngestFileAsync(
                new IngestFileItem("pump-909.log", "pump-909.log", () => File.OpenRead(logFile)),
                srcDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
            var stored = await docRepo.GetBySourceAndExternalIdAsync("us6-src", "pump-909.log");
            Assert.NotNull(stored);
            docId = stored.Id;
        }

        using (var docResp = await client.GetAsync($"/api/knowledge/documents/{docId}"))
        {
            Assert.Equal(HttpStatusCode.OK, docResp.StatusCode);
            var docJson = await docResp.Content.ReadAsStringAsync();
            Assert.Contains("Unsupported", docJson);
        }

        // 2. Admin adds .log format -> PlainText parser + Admin adds LogReport doc type with field schema
        using var putFmt = await client.PutAsJsonAsync("/api/admin/formats/log-text",
            new AdminFormatDto("log-text", [".log"], ["text/plain"], true, 1048576, "PlainText"));
        Assert.Equal(HttpStatusCode.OK, putFmt.StatusCode);

        using var putType = await client.PutAsJsonAsync("/api/admin/document-types/LogReport",
            new AdminDocumentTypeDto(
                "LogReport",
                "Equipment alarm log",
                [new AdminClassifierRuleDto("ALARM-LOG", 1.0)],
                [new AdminFieldSchemaDto("equipment_tag", "String", false, null, false)]));
        Assert.Equal(HttpStatusCode.OK, putType.StatusCode);

        // 3. Trigger US-6 reprocess and execute reprocessing from stored blob
        using var reprocessResp = await client.PostAsJsonAsync("/api/admin/reprocess", new AdminReprocessRequest("us6-src", true));
        Assert.Equal(HttpStatusCode.Accepted, reprocessResp.StatusCode);
        var reprocessDto = await reprocessResp.Content.ReadFromJsonAsync<AdminReprocessResponse>();
        Assert.NotNull(reprocessDto);
        Assert.NotEmpty(reprocessDto.QueuedJobIds);

        using (var scope = factory.Services.CreateScope())
        {
            var sourceRegistry = scope.ServiceProvider.GetRequiredService<IIngestionSourceRegistry>();
            var srcDesc = sourceRegistry.Get("us6-src")!;
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var svc = scope.ServiceProvider.GetRequiredService<IngestDocumentService>();

            await uow.BeginAsync();
            var doc = await docRepo.GetAsync(docId);
            Assert.NotNull(doc);
            await svc.ReprocessFromBlobAsync(doc, srcDesc);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // 4. Verify document is now Indexed, classified as LogReport, searchable, and outbox has AdminChangeAudited
        using (var docAfterResp = await client.GetAsync($"/api/knowledge/documents/{docId}"))
        {
            Assert.Equal(HttpStatusCode.OK, docAfterResp.StatusCode);
            var docJson = await docAfterResp.Content.ReadAsStringAsync();
            Assert.True(docJson.Contains("Indexed", StringComparison.Ordinal), docJson);
            Assert.True(docJson.Contains("LogReport", StringComparison.Ordinal), docJson);
        }

        using (var scope = factory.Services.CreateScope())
        {
            var mediator = scope.ServiceProvider.GetRequiredService<IMediator>();
            var searchRes = await mediator.Send(new HybridSearchQuery("pump P-909 bearing overtemp", ["role:Admin", "group:engineering"], TopK: 5));
            Assert.Contains(searchRes.Hits, h => h.DocumentId == docId);
        }

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        var auditCount = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited' AND payload_json::text LIKE '%format:log-text%';");
        Assert.True(auditCount >= 1);
    }

    private WebApplicationFactory<Program> ConfigureFactory(HemouApiFactory baseFactory) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });
}
