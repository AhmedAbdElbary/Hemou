extern alias MockApi;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Conversation;
using Hemou.Domain.Knowledge;
using Hemou.Domain.Knowledge.Review;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Workflow;
using MockApi::Hemou.MockInternalApi;
using Hemou.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Hemou.Security.Tests;

public sealed class ZeroLeakAndToolSecurityTests : IAsyncLifetime
{
    private readonly Testcontainers.PostgreSql.PostgreSqlContainer _pg =
        new Testcontainers.PostgreSql.PostgreSqlBuilder("pgvector/pgvector:pg17")
            .WithDatabase("hemou_sec_test")
            .WithUsername("hemou")
            .WithPassword("hemou_sec_pw")
            .Build();

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-sec-{Guid.NewGuid():N}");

    public Task InitializeAsync() => _pg.StartAsync();

    public async Task DisposeAsync()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
        await _pg.DisposeAsync();
    }

    [Fact]
    public async Task CrossUserAcl_ZeroLeaksAcrossAllSurfaces_AndZeroTokensInDebugLogs()
    {
        var logCapture = new CapturingLoggerProvider();
        using var mockApi = CreateMockApiFactory(logCapture, ["hemou-api"]);
        using var api = CreateApiFactory(logCapture, mockApi);

        var restrictedDocId = Guid.NewGuid();
        var restrictedConvId = Guid.NewGuid();
        var unitVec = CreateUnitVector();

        // Seed restricted document + chunks + metadata + review item + restricted conversation
        using (var scope = api.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
            var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
            var blobRepo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
            var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
            var reviewRepo = scope.ServiceProvider.GetRequiredService<IReviewItemRepository>();
            var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();
            var convRepo = scope.ServiceProvider.GetRequiredService<IConversationRepository>();

            await uow.BeginAsync();
            await using var ms = new MemoryStream(Encoding.UTF8.GetBytes("TOP SECRET PUMP PRESSURE 99 BAR"));
            var blob = await blobStore.PutAsync(ms);
            if (await blobRepo.GetAsync(blob.Hash) is null)
                blobRepo.Add(StoredBlob.Create(blob.Hash, blob.Size, MimeType.Parse("text/markdown")));

            var doc = Document.StoreAtL0(
                restrictedDocId,
                "sec-source",
                restrictedDocId.ToString("N"),
                "Restricted Pump Spec",
                "secret-pump.md",
                ".md",
                "text/markdown",
                MimeType.Parse("text/markdown"),
                blob.Size,
                blob.Hash,
                ContentHash.Parse(blob.Hash.Value),
                AccessControlList.Create([new Principal(PrincipalKind.Group, "restricted-docs")]));
            docRepo.Add(doc);

            var chunkId = Guid.NewGuid();
            await writer.ReplaceDocumentChunksAsync(
                restrictedDocId,
                [new ChunkProjectionInput(0, "TOP SECRET PUMP PRESSURE 99 BAR", unitVec, 10, new ChunkLocatorDto(1, 1, 1, "1", 0, 30, null, null, null, null), "Generic", true)],
                ["group:restricted-docs"],
                "docs");
            await writer.UpsertDocumentMetadataAsync(
                new DocumentMetadataProjectionInput(
                    restrictedDocId, "sec-source", "Restricted Pump Spec", "Generic", "A", true, ["group:restricted-docs"],
                    new Dictionary<string, string> { ["secret_code"] = "X-99" }));

            reviewRepo.Add(ReviewItem.CreatePending(
                Guid.NewGuid(), restrictedDocId, "drawing_title", "Low confidence"));

            var conv = Conversation.Create(restrictedConvId, "user:restricted-user", "Secret Pump Discussion");
            conv.AppendUserMessage("user:restricted-user", Guid.NewGuid(), "What is the secret pressure?");
            conv.AppendAssistantMessage("user:restricted-user", Guid.NewGuid(), "99 BAR [1].", [], new HashSet<Guid>());
            convRepo.Add(conv);

            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // Caller without group:restricted-docs (has Reader + DocumentController in group:operations)
        var opsToken = SecurityTestJwtIssuer.IssueToken("ops-user", ["Reader", "DocumentController"], ["operations"]);
        using var opsClient = api.CreateClient();
        opsClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", opsToken);

        // 1. Library list, detail, chunks, preview, download -> 0 leaks
        var listBody = await (await opsClient.GetAsync("/api/knowledge/documents")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(restrictedDocId.ToString(), listBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Restricted Pump Spec", listBody, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NotFound, (await opsClient.GetAsync($"/api/knowledge/documents/{restrictedDocId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await opsClient.GetAsync($"/api/knowledge/documents/{restrictedDocId}/chunks")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await opsClient.GetAsync($"/api/knowledge/documents/{restrictedDocId}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await opsClient.GetAsync($"/api/knowledge/documents/{restrictedDocId}/download")).StatusCode);

        // 2. Review queue -> 0 leaks
        var reviewBody = await (await opsClient.GetAsync("/api/review/items")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(restrictedDocId.ToString(), reviewBody, StringComparison.OrdinalIgnoreCase);

        // 3. Conversations -> 0 leaks
        var convListBody = await (await opsClient.GetAsync("/api/chat/conversations")).Content.ReadAsStringAsync();
        Assert.DoesNotContain(restrictedConvId.ToString(), convListBody, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.NotFound, (await opsClient.GetAsync($"/api/chat/conversations/{restrictedConvId}")).StatusCode);

        // 4. Chat stream -> abstains, 0 citations/chunks leaked
        using var chatResp = await opsClient.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "TOP SECRET PUMP PRESSURE" });
        Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
        var chatBody = await chatResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("99 BAR", chatBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("event: citation", chatBody, StringComparison.OrdinalIgnoreCase);

        // 5. Verify Debug log sink contains 0 occurrences of issued JWT and 0 Authorization: Bearer headers
        AssertZeroTokenLeaksInLogs(logCapture, opsToken);
    }

    [Fact]
    public async Task ToolPipeline_EnforcesAudienceScopeWriteRejectAndZeroTokenLogging()
    {
        var logCapture = new CapturingLoggerProvider();
        using var mockApi = CreateMockApiFactory(logCapture, ["hemou-api"]);
        using var api = CreateApiFactory(logCapture, mockApi);
        await SeedAuthorizedDocAsync(api, CreateUnitVector());

        var validToken = SecurityTestJwtIssuer.IssueToken("eng-sec-1", ["Engineer"], ["engineering"], "assets:read workorders:read");
        var missingScopeToken = SecurityTestJwtIssuer.IssueToken("eng-sec-2", ["Engineer"], ["engineering"], "openid profile");

        // 1. Valid token with assets:read succeeds against real MockInternalApi
        using var validClient = api.CreateClient();
        validClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", validToken);
        using var chatResp = await validClient.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Pump P-101" });
        Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
        var chatBody = await chatResp.Content.ReadAsStringAsync();
        Assert.Contains("\"toolName\":\"get_asset_details\"", chatBody);
        Assert.Contains("\"status\":\"Succeeded\"", chatBody);

        // 2. Missing scope -> 403 propagated as workflow.upstream_forbidden
        using var noScopeClient = api.CreateClient();
        noScopeClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", missingScopeToken);
        using var noScopeResp = await noScopeClient.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Pump P-101" });
        Assert.Equal(HttpStatusCode.OK, noScopeResp.StatusCode);
        var noScopeBody = await noScopeResp.Content.ReadAsStringAsync();
        Assert.Contains("workflow.upstream_forbidden", noScopeBody);

        // 3. Wrong audience on MockInternalApi -> 401 propagated as workflow.upstream_unauthorized
        using var strictMockApi = CreateMockApiFactory(logCapture, ["hemou-internal-api-only"]);
        using var strictApi = CreateApiFactory(logCapture, strictMockApi);
        await SeedAuthorizedDocAsync(strictApi, CreateUnitVector());
        using var strictClient = strictApi.CreateClient();
        strictClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", validToken);
        using var strictResp = await strictClient.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Pump P-101" });
        Assert.Equal(HttpStatusCode.OK, strictResp.StatusCode);
        var strictBody = await strictResp.Content.ReadAsStringAsync();
        Assert.Contains("workflow.upstream_unauthorized", strictBody);

        // 4. Zero tokens in Debug logs
        AssertZeroTokenLeaksInLogs(logCapture, validToken, missingScopeToken);
    }

    private static void AssertZeroTokenLeaksInLogs(CapturingLoggerProvider logCapture, params string[] tokens)
    {
        var entries = logCapture.Entries;
        Assert.NotEmpty(entries);
        foreach (var entry in entries)
        {
            Assert.DoesNotContain("Authorization: Bearer", entry, StringComparison.OrdinalIgnoreCase);
            foreach (var token in tokens)
                Assert.DoesNotContain(token, entry, StringComparison.Ordinal);
        }
    }

    private static WebApplicationFactory<MockInternalApiMarker> CreateMockApiFactory(
        CapturingLoggerProvider logCapture,
        string[] validAudiences) =>
        new WebApplicationFactory<MockInternalApiMarker>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("MockInternalApi:Auth:Authority", string.Empty);
            b.UseSetting("MockInternalApi:Auth:ValidIssuers:0", SecurityTestJwtIssuer.Issuer);
            for (var i = 0; i < validAudiences.Length; i++)
                b.UseSetting($"MockInternalApi:Auth:ValidAudiences:{i}", validAudiences[i]);
            b.UseSetting("MockInternalApi:Auth:RequireHttpsMetadata", "false");
            b.ConfigureLogging(lb =>
            {
                lb.SetMinimumLevel(LogLevel.Debug);
                lb.AddProvider(logCapture);
            });
            b.ConfigureServices(services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration();
                    options.TokenValidationParameters.IssuerSigningKey = SecurityTestJwtIssuer.SecurityKey;
                    options.TokenValidationParameters.ValidAudiences = validAudiences;
                });
            });
        });

    private WebApplicationFactory<Program> CreateApiFactory(
        CapturingLoggerProvider logCapture,
        WebApplicationFactory<MockInternalApiMarker> mockApiFactory)
    {
        var blobDir = Path.Combine(_tempRoot, $"blobs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(blobDir);
        var unitVec = CreateUnitVector();

        return new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production");
            b.UseSetting("ConnectionStrings:Hemou", _pg.GetConnectionString());
            b.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            b.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
            b.UseSetting("Hemou:BlobStore:LocalRootPath", blobDir);
            b.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            b.UseSetting("Hemou:Auth:Authority", string.Empty);
            b.UseSetting("Hemou:Auth:Audience", SecurityTestJwtIssuer.ApiAudience);
            b.UseSetting("Hemou:Auth:ValidIssuers:0", SecurityTestJwtIssuer.Issuer);
            b.UseSetting("Hemou:Auth:RequireHttpsMetadata", "false");
            b.ConfigureLogging(lb =>
            {
                lb.SetMinimumLevel(LogLevel.Debug);
                lb.AddProvider(logCapture);
            });
            b.ConfigureServices(services =>
            {
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration();
                    options.TokenValidationParameters.IssuerSigningKey = SecurityTestJwtIssuer.SecurityKey;
                });

                services.RemoveAll<IChatClient>();
                services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                services.AddSingleton<IChatClient>(new SecToolChatClient());
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new FixedEmbedder(unitVec));

                services.AddHttpClient<MockInternalApiClient>()
                    .ConfigurePrimaryHttpMessageHandler(() => mockApiFactory.Server.CreateHandler());
            });
        });
    }

    private static async Task SeedAuthorizedDocAsync(WebApplicationFactory<Program> api, float[] unitVec)
    {
        var docId = Guid.NewGuid();
        using var scope = api.Services.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var blobRepo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
        var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
        var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

        await uow.BeginAsync();
        await using var ms = new MemoryStream(Encoding.UTF8.GetBytes("Pump P-101 engineering manual."));
        var blob = await blobStore.PutAsync(ms);
        if (await blobRepo.GetAsync(blob.Hash) is null)
            blobRepo.Add(StoredBlob.Create(blob.Hash, blob.Size, MimeType.Parse("text/markdown")));

        docRepo.Add(Document.StoreAtL0(
            docId, "sec-eng", docId.ToString("N"), "Pump P-101 Manual", "p101.md", ".md",
            "text/markdown", MimeType.Parse("text/markdown"), blob.Size, blob.Hash,
            ContentHash.Parse(blob.Hash.Value),
            AccessControlList.Create([new Principal(PrincipalKind.Group, "engineering")])));

        await writer.ReplaceDocumentChunksAsync(
            docId,
            [new ChunkProjectionInput(0, "Pump P-101 engineering manual.", unitVec, 8, new ChunkLocatorDto(1, 1, 1, "1", 0, 29, null, null, null, null), "Generic", true)],
            ["group:engineering"],
            "docs");
        await uow.SaveChangesAsync();
        await uow.CommitAsync();
    }

    private static float[] CreateUnitVector()
    {
        var v = new float[1024];
        v[0] = 1.0f;
        return v;
    }

    private sealed class FixedEmbedder(float[] vec) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                values.Select(_ => new Embedding<float>(vec)).ToList()));

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class SecToolChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (options?.Tools is { Count: > 0 })
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, [
                    new FunctionCallContent("sec-call-1", "get_asset_details", new Dictionary<string, object?> { ["tag"] = "P-101" })
                ]);
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Checked P-101 [1].");
            }
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
