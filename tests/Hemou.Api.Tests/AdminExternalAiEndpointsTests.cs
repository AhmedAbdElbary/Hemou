using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Admin;
using Hemou.Domain.Knowledge;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class AdminExternalAiEndpointsTests(ApiPostgresFixture postgres)
{
    [Theory]
    [InlineData("Reader")]
    [InlineData("Engineer")]
    [InlineData("DocumentController")]
    [InlineData("Approver")]
    public async Task NewExternalAiAdminEndpoints_NonAdminRoles_Return403(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken($"user-{role.ToLowerInvariant()}", [role]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var testConn = await client.PostAsync("/api/admin/ai-providers/p1/test-connection", null);
        Assert.Equal(HttpStatusCode.Forbidden, testConn.StatusCode);

        using var bindProviders = await client.PutAsJsonAsync(
            "/api/admin/index-profiles/docs/providers",
            new AdminIndexProfileProvidersRequest(null, null, null));
        Assert.Equal(HttpStatusCode.Forbidden, bindProviders.StatusCode);

        using var putEgress = await client.PutAsJsonAsync(
            "/api/admin/sources/s1/external-egress",
            new AdminSourceExternalEgressRequest(false, DataClassification.Internal, true));
        Assert.Equal(HttpStatusCode.Forbidden, putEgress.StatusCode);
    }

    [Fact]
    public async Task TestConnection_UnknownId_Returns404()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.PostAsync("/api/admin/ai-providers/does-not-exist/test-connection", null);
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
    }

    [Fact]
    public async Task TestConnection_LoopbackServer_SucceedsAndNeverLeaksSentinelKey()
    {
        const string sentinelKey = "sk-SENTINEL-TEST-KEY-NEVER-LEAK-4242";
        const string envVarName = "HEMOU_M12_TEST_CONN_SENTINEL";
        Environment.SetEnvironmentVariable(envVarName, sentinelKey);

        string? receivedAuth = null;
        await using var fakeServer = await StartLoopbackServerAsync(async ctx =>
        {
            receivedAuth = ctx.Request.Headers.Authorization.ToString();
            ctx.Response.ContentType = "application/json";
            var vector = new float[1024];
            vector[0] = 0.25f;
            var payload = JsonSerializer.Serialize(new
            {
                model = "text-embedding-3-small",
                data = new[] { new { index = 0, embedding = vector } }
            });
            await ctx.Response.WriteAsync(payload);
        });

        try
        {
            using var baseFactory = new HemouApiFactory();
            using var factory = ConfigureFactory(baseFactory, allowLoopback: true);
            using var client = factory.CreateClient();

            var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            var providerId = $"ext-emb-{Guid.NewGuid():N}";
            using var putResp = await client.PutAsJsonAsync(
                $"/api/admin/ai-providers/{providerId}",
                new AdminAiProviderUpsertRequest(
                    "Embedding",
                    "OpenAICompatible",
                    fakeServer.BaseUrl,
                    "text-embedding-3-small",
                    null,
                    $"env:{envVarName}",
                    true,
                    SupportsEmbeddings: true,
                    SupportsExtraction: false,
                    SupportsOcr: false,
                    AuthScheme: "bearer",
                    AuthHeaderName: null,
                    IsExternal: true,
                    EmbeddingDimensions: 1024));
            Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

            using var testResp = await client.PostAsync($"/api/admin/ai-providers/{providerId}/test-connection", null);
            Assert.Equal(HttpStatusCode.OK, testResp.StatusCode);

            var rawBody = await testResp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(sentinelKey, rawBody, StringComparison.Ordinal);

            var result = JsonSerializer.Deserialize<AdminAiProviderTestConnectionResult>(
                rawBody,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotNull(result);
            Assert.Equal("ok", result.Status);
            Assert.Equal("text-embedding-3-small", result.Model);
            Assert.Equal(1024, result.Dimensions);
            Assert.Null(result.ErrorCode);
            Assert.Equal($"Bearer {sentinelKey}", receivedAuth);

            // Verify sentinel key is absent from outbox audit payloads and audit event was enqueued
            await using var conn = new NpgsqlConnection(postgres.ConnectionString);
            await conn.OpenAsync();
            var outboxPayloads = (await conn.QueryAsync<string>(
                "SELECT payload_json::text FROM hemou_meta.outbox_messages WHERE event_type = 'AdminChangeAudited';"))
                .ToArray();
            Assert.Contains(outboxPayloads, p => p.Contains("AiProviderConnectionTested", StringComparison.Ordinal));
            Assert.All(outboxPayloads, p => Assert.DoesNotContain(sentinelKey, p, StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVarName, null);
        }
    }

    [Fact]
    public async Task TestConnection_BlockedMetadataEndpoint_ReturnsEndpointBlockedWithZeroRequests()
    {
        const string sentinelKey = "sk-SENTINEL-BLOCKED-9911";
        const string envVarName = "HEMOU_M12_BLOCKED_SENTINEL";
        Environment.SetEnvironmentVariable(envVarName, sentinelKey);

        try
        {
            using var baseFactory = new HemouApiFactory();
            using var factory = ConfigureFactory(baseFactory, allowLoopback: false);
            using var client = factory.CreateClient();

            var providerId = $"blocked-meta-{Guid.NewGuid():N}";
            await using (var conn = new NpgsqlConnection(postgres.ConnectionString))
            {
                await conn.OpenAsync();
                await conn.ExecuteAsync(
                    """
                    INSERT INTO hemou_meta.admin_ai_providers
                        (id, role, provider, endpoint, model, secret_ref, is_active, supports_extraction, auth_scheme, is_external, updated_at)
                    VALUES
                        (@Id, 'Chat', 'OpenAICompatible', 'http://169.254.169.254/latest/meta-data', 'gpt-4o-mini', @SecretRef, true, true, 'bearer', true, now());
                    """,
                    new { Id = providerId, SecretRef = $"env:{envVarName}" });
            }

            var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var resp = await client.PostAsync($"/api/admin/ai-providers/{providerId}/test-connection", null);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

            var raw = await resp.Content.ReadAsStringAsync();
            Assert.DoesNotContain(sentinelKey, raw, StringComparison.Ordinal);

            var result = JsonSerializer.Deserialize<AdminAiProviderTestConnectionResult>(
                raw,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.NotNull(result);
            Assert.Equal("failed", result.Status);
            Assert.Equal("endpoint_blocked", result.ErrorCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable(envVarName, null);
        }
    }

    [Fact]
    public async Task BindIndexProfileProviders_ValidatesDimensionMismatchAndPersistsValidBinding()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory, allowLoopback: true);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var profileName = $"m12-prof-{suffix}";
        var badEmbId = $"emb-768-{suffix}";
        var goodEmbId = $"emb-1024-{suffix}";
        var extId = $"ext-llm-{suffix}";

        using var createProf = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "qwen3-embedding:0.6b", 1024, "english", 400, 600, 50));
        Assert.Equal(HttpStatusCode.OK, createProf.StatusCode);

        using var putBadEmb = await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{badEmbId}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "OpenAICompatible", "https://api.example.com", "embed-768", null, null, true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: true, EmbeddingDimensions: 768));
        Assert.Equal(HttpStatusCode.OK, putBadEmb.StatusCode);

        using var putGoodEmb = await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{goodEmbId}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "OpenAICompatible", "https://api.example.com", "embed-1024", null, null, true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: true, EmbeddingDimensions: 1024));
        Assert.Equal(HttpStatusCode.OK, putGoodEmb.StatusCode);

        using var putExt = await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{extId}",
            new AdminAiProviderUpsertRequest(
                "Chat", "OpenAICompatible", "https://api.example.com", "gpt-4o-mini", null, null, true,
                SupportsExtraction: true, AuthScheme: "none", IsExternal: true));
        Assert.Equal(HttpStatusCode.OK, putExt.StatusCode);

        // Dimension mismatch -> 400
        using var mismatchResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}/providers",
            new AdminIndexProfileProvidersRequest(badEmbId, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, mismatchResp.StatusCode);
        var mismatchBody = await mismatchResp.Content.ReadAsStringAsync();
        Assert.Contains("admin.embedding_dimension_mismatch", mismatchBody, StringComparison.Ordinal);

        // Capability mismatch (using extraction provider for embedding) -> 400
        using var capMismatch = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}/providers",
            new AdminIndexProfileProvidersRequest(extId, null, null));
        Assert.Equal(HttpStatusCode.BadRequest, capMismatch.StatusCode);

        // Valid binding -> 200
        using var validResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}/providers",
            new AdminIndexProfileProvidersRequest(goodEmbId, extId, null));
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);

        using var listResp = await client.GetAsync("/api/admin/index-profiles");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var profiles = await listResp.Content.ReadFromJsonAsync<AdminIndexProfileDto[]>();
        var saved = profiles?.FirstOrDefault(p => p.Name == profileName);
        Assert.NotNull(saved);
        Assert.Equal(goodEmbId, saved.EmbeddingProviderId);
        Assert.Equal(extId, saved.ExtractionProviderId);
        Assert.Null(saved.OcrProviderId);
    }

    [Fact]
    public async Task UpsertIndexProfile_ValidatesProviderExistence_Activity_Capabilities_AndDimensions()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var profileName = $"m12-gen-{Guid.NewGuid():N}"[..20];
        var inactiveId = $"inact-{Guid.NewGuid():N}"[..16];
        var badDimEmbId = $"emb768-{Guid.NewGuid():N}"[..16];
        var goodEmbId = $"emb1024-{Guid.NewGuid():N}"[..16];
        var extId = $"ext-{Guid.NewGuid():N}"[..16];
        var ocrId = $"ocr-{Guid.NewGuid():N}"[..16];

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{inactiveId}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "OpenAICompatible", "https://api.example.com", "embed-1024", null, null, IsActive: false,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: true, EmbeddingDimensions: 1024))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{badDimEmbId}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "OpenAICompatible", "https://api.example.com", "embed-768", null, null, IsActive: true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: true, EmbeddingDimensions: 768))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{goodEmbId}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "OpenAICompatible", "https://api.example.com", "embed-1024", null, null, IsActive: true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: true, EmbeddingDimensions: 1024))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{extId}",
            new AdminAiProviderUpsertRequest(
                "Chat", "OpenAICompatible", "https://api.example.com", "gpt-4o-mini", null, null, IsActive: true,
                SupportsExtraction: true, AuthScheme: "none", IsExternal: true))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/{ocrId}",
            new AdminAiProviderUpsertRequest(
                "Ocr", "ExternalOcrHttp", "https://ocr.example.com/recognize", "ocr-v1", null, null, IsActive: true,
                SupportsOcr: true, AuthScheme: "none", IsExternal: true))).StatusCode);

        // Missing provider ID -> 400 admin.invalid_ai_provider (never 500 FK 23503)
        using var missingResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "embed-1024", 1024, "english", 400, 600, 50, EmbeddingProviderId: "missing-provider"));
        Assert.Equal(HttpStatusCode.BadRequest, missingResp.StatusCode);
        Assert.Contains("admin.invalid_ai_provider", await missingResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Inactive provider ID -> 400 admin.ai_provider_inactive
        using var inactiveResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "embed-1024", 1024, "english", 400, 600, 50, EmbeddingProviderId: inactiveId));
        Assert.Equal(HttpStatusCode.BadRequest, inactiveResp.StatusCode);
        Assert.Contains("admin.ai_provider_inactive", await inactiveResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Wrong capability on extraction / ocr / embedding -> 400 admin.ai_provider_capability_mismatch
        using var wrongCapExtResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "embed-1024", 1024, "english", 400, 600, 50, ExtractionProviderId: goodEmbId));
        Assert.Equal(HttpStatusCode.BadRequest, wrongCapExtResp.StatusCode);
        Assert.Contains("admin.ai_provider_capability_mismatch", await wrongCapExtResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        using var wrongCapOcrResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "embed-1024", 1024, "english", 400, 600, 50, OcrProviderId: extId));
        Assert.Equal(HttpStatusCode.BadRequest, wrongCapOcrResp.StatusCode);
        Assert.Contains("admin.ai_provider_capability_mismatch", await wrongCapOcrResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Dimension mismatch -> 400 admin.embedding_dimension_mismatch
        using var dimMismatchResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "embed-1024", 1024, "english", 400, 600, 50, EmbeddingProviderId: badDimEmbId));
        Assert.Equal(HttpStatusCode.BadRequest, dimMismatchResp.StatusCode);
        Assert.Contains("admin.embedding_dimension_mismatch", await dimMismatchResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Valid general PUT with all three stage providers -> 200
        using var okResp = await client.PutAsJsonAsync(
            $"/api/admin/index-profiles/{profileName}",
            new AdminIndexProfileDto(profileName, "embed-1024", 1024, "english", 400, 600, 50, goodEmbId, extId, ocrId));
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);
    }

    [Fact]
    public async Task UpsertAiProvider_RejectsIsExternalFalse_WhenNotVerifiablyLocal()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // OpenAI with isExternal=false -> 400 admin.provider_not_verifiably_local
        using var openAiResp = await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/fake-local-{Guid.NewGuid():N}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "OpenAI", "https://api.openai.com", "text-embedding-3-small", null, null, true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: false, EmbeddingDimensions: 1024));
        Assert.Equal(HttpStatusCode.BadRequest, openAiResp.StatusCode);
        Assert.Contains("admin.provider_not_verifiably_local", await openAiResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Ollama on non-trusted remote host with isExternal=false -> 400 admin.provider_not_verifiably_local
        using var remoteOllamaResp = await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/remote-ollama-{Guid.NewGuid():N}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "Ollama", "https://ollama.example.com", "qwen3-embedding:0.6b", null, null, true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: false, EmbeddingDimensions: 1024));
        Assert.Equal(HttpStatusCode.BadRequest, remoteOllamaResp.StatusCode);
        Assert.Contains("admin.provider_not_verifiably_local", await remoteOllamaResp.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Ollama on loopback with isExternal=false -> 200 OK
        using var localOllamaResp = await client.PutAsJsonAsync(
            $"/api/admin/ai-providers/local-ollama-{Guid.NewGuid():N}",
            new AdminAiProviderUpsertRequest(
                "Embedding", "Ollama", "http://127.0.0.1:11434", "qwen3-embedding:0.6b", null, null, true,
                SupportsEmbeddings: true, AuthScheme: "none", IsExternal: false, EmbeddingDimensions: 1024));
        Assert.Equal(HttpStatusCode.OK, localOllamaResp.StatusCode);
    }

    [Fact]
    public async Task UpdateSourceExternalEgress_RejectsConfidentialAndRestricted_AllowsInternal()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-m12", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var sourceName = $"m12-src-{Guid.NewGuid():N}"[..20];
        using var putSrc = await client.PutAsJsonAsync(
            $"/api/admin/sources/{sourceName}",
            new AdminSourceDto(sourceName, "Document", ".", "docs", ["group:eng"], true, DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.OK, putSrc.StatusCode);

        foreach (var blockedClass in new[] { DataClassification.Confidential, DataClassification.Restricted })
        {
            using var badResp = await client.PutAsJsonAsync(
                $"/api/admin/sources/{sourceName}/external-egress",
                new AdminSourceExternalEgressRequest(true, blockedClass, true));
            Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);
            var body = await badResp.Content.ReadAsStringAsync();
            Assert.Contains("admin.egress_not_allowed_for_classification", body, StringComparison.Ordinal);
        }

        using var okResp = await client.PutAsJsonAsync(
            $"/api/admin/sources/{sourceName}/external-egress",
            new AdminSourceExternalEgressRequest(true, DataClassification.Internal, true));
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        using var listResp = await client.GetAsync("/api/admin/sources");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);
        var sources = await listResp.Content.ReadFromJsonAsync<AdminSourceDto[]>();
        var saved = sources?.FirstOrDefault(s => s.Name == sourceName);
        Assert.NotNull(saved);
        Assert.True(saved.AllowExternalAiEgress);
        Assert.Equal(DataClassification.Internal, saved.DataClassification);
        Assert.True(saved.PiiRedactionBeforeExternal);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> ConfigureFactory(
        HemouApiFactory baseFactory,
        bool allowLoopback = false) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting(
                "Hemou:ExternalAi:AllowInsecureLoopbackForDevelopment",
                allowLoopback ? "true" : "false");
        });

    private static async Task<LoopbackServerHandle> StartLoopbackServerAsync(RequestDelegate handler)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        app.Run(handler);
        await app.StartAsync();
        var url = app.Urls.First();
        return new LoopbackServerHandle(app, url);
    }

    private sealed class LoopbackServerHandle(WebApplication app, string baseUrl) : IAsyncDisposable
    {
        public string BaseUrl { get; } = baseUrl;
        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
