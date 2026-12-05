using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Infrastructure.Admin;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class AdminEndpointsTests(ApiPostgresFixture postgres)
{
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
                new AdminAiProviderUpsertRequest("Chat", "AzureOpenAI", "https://example.openai.azure.com", "gpt-4o-mini", "gpt-4o-mini", envVarName, true));
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

            var putRaw = await putResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(sentinel, putRaw, StringComparison.Ordinal);

            var putDto = await putResp.Content.ReadFromJsonAsync<AdminAiProviderDto>();
            Assert.NotNull(putDto);
            Assert.True(putDto.HasSecret);
            Assert.Equal(envVarName, putDto.SecretRef);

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

        using var reprocessResp = await client.PostAsJsonAsync("/api/admin/reprocess", new AdminReprocessRequest(null, true));
        Assert.Equal(HttpStatusCode.Accepted, reprocessResp.StatusCode);
        var reprocessBody = await reprocessResp.Content.ReadFromJsonAsync<AdminReprocessResponse>();
        Assert.NotNull(reprocessBody);
    }

    private WebApplicationFactory<Program> ConfigureFactory(HemouApiFactory baseFactory) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });
}
