extern alias MockApi;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Dapper;
using Hemou.Application.Common;
using Hemou.Application.Knowledge;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Knowledge;
using Hemou.Infrastructure.Persistence;
using Hemou.Infrastructure.Workflow;
using Hemou.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using MockApi::Hemou.MockInternalApi;
using Npgsql;

namespace Hemou.Security.Tests;

public sealed class WorkflowApprovalSecurityTests : IAsyncLifetime
{
    private readonly Testcontainers.PostgreSql.PostgreSqlContainer _pg =
        new Testcontainers.PostgreSql.PostgreSqlBuilder("pgvector/pgvector:pg17")
            .WithDatabase("hemou_wf_sec_test")
            .WithUsername("hemou")
            .WithPassword("hemou_sec_pw")
            .Build();

    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-wf-sec-{Guid.NewGuid():N}");
    private readonly string _mockDbPath = Path.Combine(Path.GetTempPath(), $"hemou-wf-sec-mock-{Guid.NewGuid():N}.db");

    public Task InitializeAsync() => _pg.StartAsync();

    public async Task DisposeAsync()
    {
        if (Directory.Exists(_tempRoot))
            Directory.Delete(_tempRoot, recursive: true);
        TryDelete(_mockDbPath);
        TryDelete($"{_mockDbPath}-wal");
        TryDelete($"{_mockDbPath}-shm");
        await _pg.DisposeAsync();
    }

    [Fact]
    public async Task Qa2_ApprovalLifecycle_EnforcesAclOnListDetailWorkflowStreamReplayDecisionAndZeroTokenPersistence()
    {
        using var mockApi = CreateMockApiFactory();
        using var api = CreateApiFactory(mockApi);

        var restrictedDocId = await SeedRestrictedDocumentAsync(api, allowedRole: "engineering-lead");

        // 1. Query-string access_token must be rejected on /api/approvals/stream
        var engineerToken = SecurityTestJwtIssuer.IssueToken(
            "eng-1",
            ["Engineer"],
            ["engineering-lead"],
            scope: "assets:read workorders:read changerequests:read");

        using (var unauthClient = api.CreateClient())
        {
            using var qsResp = await unauthClient.GetAsync($"/api/approvals/stream?access_token={Uri.EscapeDataString(engineerToken)}");
            Assert.Equal(HttpStatusCode.Unauthorized, qsResp.StatusCode);

            unauthClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", engineerToken);
            using var qsAuthedResp = await unauthClient.GetAsync($"/api/approvals/stream?access_token={Uri.EscapeDataString(engineerToken)}");
            Assert.Equal(HttpStatusCode.Unauthorized, qsAuthedResp.StatusCode);
        }

        // 2. Subscribe restricted Approver (lacks engineering-lead group), unrelated Reader, AND authorized Approver (positive control) to live SSE stream BEFORE drafting
        var restrictedApproverToken = SecurityTestJwtIssuer.IssueToken(
            "approver-restricted",
            ["Approver"],
            ["operations"],
            scope: "changerequests:read changerequests:write workorders:read workorders:write");

        var authorizedApproverToken = SecurityTestJwtIssuer.IssueToken(
            "approver-auth",
            ["Approver"],
            ["engineering-lead"],
            scope: "changerequests:read changerequests:write workorders:read workorders:write");

        var unrelatedUserToken = SecurityTestJwtIssuer.IssueToken(
            "reader-unrelated",
            ["Reader"],
            ["operations"],
            scope: "assets:read");

        using var streamCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var restrictedSseClient = api.CreateClient();
        restrictedSseClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", restrictedApproverToken);
        using var restrictedSseReq = new HttpRequestMessage(HttpMethod.Get, "/api/approvals/stream");
        using var restrictedSseResp = await restrictedSseClient.SendAsync(restrictedSseReq, HttpCompletionOption.ResponseHeadersRead, streamCts.Token);
        Assert.Equal(HttpStatusCode.OK, restrictedSseResp.StatusCode);

        using var authSseClient = api.CreateClient();
        authSseClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authorizedApproverToken);
        using var authSseReq = new HttpRequestMessage(HttpMethod.Get, "/api/approvals/stream");
        using var authSseResp = await authSseClient.SendAsync(authSseReq, HttpCompletionOption.ResponseHeadersRead, streamCts.Token);
        Assert.Equal(HttpStatusCode.OK, authSseResp.StatusCode);

        using var unrelatedSseClient = api.CreateClient();
        unrelatedSseClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", unrelatedUserToken);
        using var unrelatedSseReq = new HttpRequestMessage(HttpMethod.Get, "/api/approvals/stream");
        using var unrelatedSseResp = await unrelatedSseClient.SendAsync(unrelatedSseReq, HttpCompletionOption.ResponseHeadersRead, streamCts.Token);
        Assert.Equal(HttpStatusCode.OK, unrelatedSseResp.StatusCode);

        var restrictedLiveBuffer = new StringBuilder();
        var unrelatedLiveBuffer = new StringBuilder();
        var authLiveBuffer = new StringBuilder();
        var restrictedReadTask = PumpStreamAsync(await restrictedSseResp.Content.ReadAsStreamAsync(streamCts.Token), restrictedLiveBuffer, streamCts.Token);
        var unrelatedReadTask = PumpStreamAsync(await unrelatedSseResp.Content.ReadAsStreamAsync(streamCts.Token), unrelatedLiveBuffer, streamCts.Token);
        var authReadTask = PumpStreamAsync(await authSseResp.Content.ReadAsStreamAsync(streamCts.Token), authLiveBuffer, streamCts.Token);

        // 3. Engineer triggers chat -> model selects create_change_request -> approval_required SSE emitted
        using var engClient = api.CreateClient();
        engClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", engineerToken);

        using var chatResp = await engClient.PostAsJsonAsync("/api/chat/stream", new
        {
            message = "Raise a change request for spec SP-200 section 4.2"
        });
        Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
        var chatSseBody = await chatResp.Content.ReadAsStringAsync();
        Assert.True(chatSseBody.Contains("event: approval_required", StringComparison.Ordinal), $"Unexpected SSE body:\n{chatSseBody}");

        var approvalId = ExtractApprovalIdFromChatSse(chatSseBody);
        var workflowRunId = ExtractWorkflowRunIdFromChatSse(chatSseBody);

        // 4. Unrelated user denied on list/detail/workflow/decision/reauthorize
        using var unrelatedClient = api.CreateClient();
        unrelatedClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", unrelatedUserToken);
        Assert.DoesNotContain(approvalId.ToString(), await (await unrelatedClient.GetAsync("/api/approvals")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await unrelatedClient.GetAsync($"/api/approvals/{approvalId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await unrelatedClient.GetAsync($"/api/workflows/{workflowRunId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelatedClient.PostAsJsonAsync($"/api/approvals/{approvalId}/decision", new { action = 0, expectedRowVersion = 1, expectedPayloadHash = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await unrelatedClient.PostAsJsonAsync($"/api/approvals/{approvalId}/reauthorize", new { expectedRowVersion = 1, expectedPayloadHash = "x" })).StatusCode);

        // 5. Restricted Approver (has Approver role + write scope, but LACKS document ACL) denied on list/detail/workflow/decision/reauthorize
        Assert.DoesNotContain(approvalId.ToString(), await (await restrictedSseClient.GetAsync("/api/approvals")).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await restrictedSseClient.GetAsync($"/api/approvals/{approvalId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await restrictedSseClient.GetAsync($"/api/workflows/{workflowRunId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await restrictedSseClient.PostAsJsonAsync($"/api/approvals/{approvalId}/decision", new { action = 0, expectedRowVersion = 1, expectedPayloadHash = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await restrictedSseClient.PostAsJsonAsync($"/api/approvals/{approvalId}/reauthorize", new { expectedRowVersion = 1, expectedPayloadHash = "x" })).StatusCode);

        // 6. Authorized Approver approves -> executed once; stale rowVersion -> 409; second approve -> 409 Conflict (never twice)
        using var authApproverClient = api.CreateClient();
        authApproverClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", authorizedApproverToken);

        using var authDetailResp = await authApproverClient.GetAsync($"/api/approvals/{approvalId}");
        Assert.Equal(HttpStatusCode.OK, authDetailResp.StatusCode);
        var detailDto = await authDetailResp.Content.ReadFromJsonAsync<ApprovalDetailDto>();
        Assert.NotNull(detailDto);

        // Stale rowVersion / payloadHash -> 409 workflow.stale_confirmation with refreshed approval in extensions
        using var staleResp = await authApproverClient.PostAsJsonAsync($"/api/approvals/{approvalId}/decision", new
        {
            action = ApprovalDecisionAction.Approve,
            expectedRowVersion = detailDto.RowVersion,
            expectedPayloadHash = "stale-hash"
        });
        Assert.Equal(HttpStatusCode.Conflict, staleResp.StatusCode);
        var staleBody = await staleResp.Content.ReadAsStringAsync();
        Assert.Contains("workflow.stale_confirmation", staleBody, StringComparison.Ordinal);
        Assert.Contains(detailDto.PayloadHash, staleBody, StringComparison.Ordinal);

        // Omitted expectedRowVersion/expectedPayloadHash -> fails closed (400/409) and never dispatches
        using var omittedDecisionResp = await authApproverClient.PostAsJsonAsync($"/api/approvals/{approvalId}/decision", new
        {
            action = ApprovalDecisionAction.Approve
        });
        Assert.True(omittedDecisionResp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);

        using var omittedReauthResp = await authApproverClient.PostAsJsonAsync($"/api/approvals/{approvalId}/reauthorize", new { });
        Assert.True(omittedReauthResp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);

        using var approveResp = await authApproverClient.PostAsJsonAsync($"/api/approvals/{approvalId}/decision", new
        {
            action = ApprovalDecisionAction.Approve,
            expectedRowVersion = detailDto.RowVersion,
            expectedPayloadHash = detailDto.PayloadHash,
            decisionNote = "Approved in QA-2"
        });
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);
        var approveJson = await approveResp.Content.ReadAsStringAsync();
        Assert.Contains("\"status\":\"Executed\"", approveJson, StringComparison.OrdinalIgnoreCase);

        using var secondApproveResp = await authApproverClient.PostAsJsonAsync($"/api/approvals/{approvalId}/decision", new
        {
            action = ApprovalDecisionAction.Approve,
            expectedRowVersion = detailDto.RowVersion + 1,
            expectedPayloadHash = detailDto.PayloadHash
        });
        Assert.Equal(HttpStatusCode.Conflict, secondApproveResp.StatusCode);

        // 7. Give live stream pumps a moment to drain, then cancel and assert outside catch (non-vacuous)
        await Task.Delay(300);
        streamCts.Cancel();
        await Task.WhenAll(restrictedReadTask, unrelatedReadTask, authReadTask);

        var authLiveText = authLiveBuffer.ToString();
        var restrictedLiveText = restrictedLiveBuffer.ToString();
        var unrelatedLiveText = unrelatedLiveBuffer.ToString();

        Assert.Contains(approvalId.ToString(), authLiveText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Executed", authLiveText, StringComparison.Ordinal);
        Assert.DoesNotContain(approvalId.ToString(), restrictedLiveText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(approvalId.ToString(), unrelatedLiveText, StringComparison.OrdinalIgnoreCase);

        // 8. Replay SSE from a REAL earlier event id: authorized approver receives subsequent event(s); restricted approver & unrelated user receive 0
        var firstEventId = ExtractFirstEventId(authLiveText);
        Assert.False(string.IsNullOrWhiteSpace(firstEventId));

        var authReplayText = await ReadReplayAsync(api, authorizedApproverToken, firstEventId);
        Assert.Contains(approvalId.ToString(), authReplayText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Executed", authReplayText, StringComparison.Ordinal);

        var restrictedReplayText = await ReadReplayAsync(api, restrictedApproverToken, firstEventId);
        Assert.DoesNotContain(approvalId.ToString(), restrictedReplayText, StringComparison.OrdinalIgnoreCase);

        var unrelatedReplayText = await ReadReplayAsync(api, unrelatedUserToken, firstEventId);
        Assert.DoesNotContain(approvalId.ToString(), unrelatedReplayText, StringComparison.OrdinalIgnoreCase);

        // 9. HTTP-level SoD -> 403 Forbidden (requester holding Approver role)
        var selfApproverToken = SecurityTestJwtIssuer.IssueToken(
            "eng-self-approver",
            ["Engineer", "Approver"],
            ["engineering-lead"],
            scope: "changerequests:read changerequests:write");
        using var selfClient = api.CreateClient();
        selfClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", selfApproverToken);
        using var selfChatResp = await selfClient.PostAsJsonAsync("/api/chat/stream", new
        {
            message = "Raise a change request for spec SP-200 section 4.2"
        });
        Assert.Equal(HttpStatusCode.OK, selfChatResp.StatusCode);
        var selfApprovalId = ExtractApprovalIdFromChatSse(await selfChatResp.Content.ReadAsStringAsync());
        using var sodResp = await selfClient.PostAsJsonAsync($"/api/approvals/{selfApprovalId}/decision", new
        {
            action = ApprovalDecisionAction.Approve,
            expectedRowVersion = 1,
            expectedPayloadHash = "x"
        });
        Assert.Equal(HttpStatusCode.Forbidden, sodResp.StatusCode);

        // 10. Zero token persistence across ALL workflow.* text/jsonb columns + SSE buffer
        await using var conn = new NpgsqlConnection(_pg.GetConnectionString());
        await conn.OpenAsync();
        var runStates = (await conn.QueryAsync<string>("SELECT serialized_agent_state::text FROM workflow.workflow_runs;")).ToArray();
        var stepSummaries = (await conn.QueryAsync<string>("SELECT summary_json::text FROM workflow.workflow_steps;")).ToArray();
        var approvalPayloads = (await conn.QueryAsync<string>(
            """
            SELECT coalesce(before_state::text,'') || coalesce(after_state::text,'') ||
                   coalesce(final_validated_args::text,'') || coalesce(edited_args::text,'') ||
                   coalesce(decision_note,'')
            FROM workflow.approval_requests;
            """)).ToArray();

        foreach (var text in runStates.Concat(stepSummaries).Concat(approvalPayloads).Append(authLiveText))
        {
            Assert.DoesNotContain("eyJ", text, StringComparison.Ordinal);
            Assert.DoesNotContain("access_token", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("refresh_token", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task SseStream_WithShortLivedToken_TerminatesAtJwtExp_AndDeliversNothingAfterExpiry()
    {
        using var mockApi = CreateMockApiFactory();
        using var api = CreateApiFactory(mockApi);
        _ = api.Services;

        var shortToken = SecurityTestJwtIssuer.IssueToken(
            "approver-short-sse",
            ["Approver"],
            ["engineering-lead"],
            scope: "changerequests:read changerequests:write",
            lifetime: TimeSpan.FromSeconds(2));

        using var sseClient = api.CreateClient();
        sseClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", shortToken);

        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/approvals/stream");
        using var resp = await sseClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var stream = await resp.Content.ReadAsStreamAsync();
        using var timeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var buffer = new StringBuilder();
        await PumpStreamAsync(stream, buffer, timeoutCts.Token);

        // Stream must terminate cleanly on its own at token exp (before 8s safety timeout)
        Assert.False(timeoutCts.IsCancellationRequested);
        Assert.Contains(": connected", buffer.ToString(), StringComparison.Ordinal);
    }

    private static float[] CreateUnitVector()
    {
        var vec = new float[1024];
        vec[0] = 1.0f;
        return vec;
    }

    private async Task<Guid> SeedRestrictedDocumentAsync(WebApplicationFactory<Program> api, string allowedRole)
    {
        var docId = Guid.NewGuid();
        var unitVec = CreateUnitVector();
        using var scope = api.Services.CreateScope();
        var uow = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var blobStore = scope.ServiceProvider.GetRequiredService<IBlobStore>();
        var blobRepo = scope.ServiceProvider.GetRequiredService<IStoredBlobRepository>();
        var docRepo = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();
        var writer = scope.ServiceProvider.GetRequiredService<IRetrievalProjectionWriter>();

        await uow.BeginAsync();
        await using var ms = new MemoryStream(Encoding.UTF8.GetBytes("Raise change request for spec SP-200 section 4.2: duplex SS impeller upgrade."));
        var blob = await blobStore.PutAsync(ms);
        if (await blobRepo.GetAsync(blob.Hash) is null)
            blobRepo.Add(StoredBlob.Create(blob.Hash, blob.Size, MimeType.Parse("text/markdown")));

        docRepo.Add(Document.StoreAtL0(
            docId,
            "sec-eng",
            docId.ToString("N"),
            "SP-200 Restricted Spec",
            "sp200.md",
            ".md",
            "text/markdown",
            MimeType.Parse("text/markdown"),
            blob.Size,
            blob.Hash,
            ContentHash.Parse(blob.Hash.Value),
            AccessControlList.Create([new Principal(PrincipalKind.Group, allowedRole)])));

        await writer.ReplaceDocumentChunksAsync(
            docId,
            [new ChunkProjectionInput(0, "Raise change request for spec SP-200 section 4.2: duplex SS impeller upgrade.", unitVec, 12, new ChunkLocatorDto(1, 1, 1, "4.2", 0, 54, null, null, null, null), "Generic", true)],
            [$"group:{allowedRole}"],
            "docs");

        await uow.SaveChangesAsync();
        await uow.CommitAsync();
        return docId;
    }

    private WebApplicationFactory<MockInternalApiMarker> CreateMockApiFactory()
    {
        return new WebApplicationFactory<MockInternalApiMarker>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, cfg) =>
                {
                    cfg.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["MockInternalApi:Auth:Authority"] = SecurityTestJwtIssuer.Issuer,
                        ["MockInternalApi:Auth:ValidIssuers:0"] = SecurityTestJwtIssuer.Issuer,
                        ["MockInternalApi:Auth:ValidAudiences:0"] = "hemou-api",
                        ["MockInternalApi:Auth:RequireHttpsMetadata"] = "false",
                        ["MockInternalApi:Storage:DatabasePath"] = _mockDbPath
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        options.Authority = null;
                        options.Configuration = new OpenIdConnectConfiguration();
                        options.TokenValidationParameters.IssuerSigningKey = SecurityTestJwtIssuer.SecurityKey;
                    });
                });
            });
    }

    private WebApplicationFactory<Program> CreateApiFactory(WebApplicationFactory<MockInternalApiMarker> mockApi)
    {
        Directory.CreateDirectory(_tempRoot);
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Production");
                builder.UseSetting("ConnectionStrings:Hemou", _pg.GetConnectionString());
                builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
                builder.UseSetting("Hemou:BlobStore:Provider", "LocalFileSystem");
                builder.UseSetting("Hemou:BlobStore:LocalRootPath", _tempRoot);
                builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
                builder.UseSetting("Hemou:Auth:Authority", string.Empty);
                builder.UseSetting("Hemou:Auth:Audience", SecurityTestJwtIssuer.ApiAudience);
                builder.UseSetting("Hemou:Auth:ValidIssuers:0", SecurityTestJwtIssuer.Issuer);
                builder.UseSetting("Hemou:Auth:RequireHttpsMetadata", "false");
                builder.UseSetting("Hemou:Ai:Provider", "Ollama");
                builder.UseSetting("Hemou:Ai:Endpoint", "http://127.0.0.1:11434");
                builder.UseSetting("Hemou:Ai:ChatModel", "llama3.2:3b");
                builder.UseSetting("Hemou:Ai:EmbeddingModel", "qwen3-embedding:0.6b");
                builder.UseSetting("Hemou:Ai:EmbeddingDimensions", "1024");
                builder.UseSetting("Hemou:Tools:InternalApiBaseUrl", "http://localhost");
                builder.UseSetting("Hemou:Tools:EnabledTools:0", "create_change_request");
                builder.UseSetting("Hemou:Tools:EnabledTools:1", "update_work_order");
                builder.UseSetting("Hemou:Workflows:EnforceSeparationOfDuties", "true");
                builder.ConfigureServices(services =>
                {
                    services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        options.Authority = null;
                        options.Configuration = new OpenIdConnectConfiguration();
                        options.TokenValidationParameters.IssuerSigningKey = SecurityTestJwtIssuer.SecurityKey;
                    });

                    services.RemoveAll<IChatClient>();
                    services.AddSingleton<IChatClient>(new WriteToolSelectingChatClient());

                    services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                    services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(new FixedEmbeddingGenerator());

                    services.RemoveAll<MockInternalApiClient>();
                    services.AddSingleton(_ => new MockInternalApiClient(mockApi.CreateDefaultClient()));
                });
            });
    }

    private static Guid ExtractApprovalIdFromChatSse(string sseBody)
    {
        foreach (var line in sseBody.Split('\n'))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var json = line[5..].Trim();
            if (!json.Contains("\"approvalRequired\"", StringComparison.Ordinal))
                continue;

            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("approvalRequired").GetProperty("approvalId").GetGuid();
        }

        throw new InvalidOperationException($"approvalRequired event not found in SSE body: {sseBody}");
    }

    private static Guid ExtractWorkflowRunIdFromChatSse(string sseBody)
    {
        foreach (var line in sseBody.Split('\n'))
        {
            if (!line.StartsWith("data:", StringComparison.Ordinal))
                continue;

            var json = line[5..].Trim();
            if (!json.Contains("\"approvalRequired\"", StringComparison.Ordinal))
                continue;

            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.GetProperty("approvalRequired").GetProperty("workflowRunId").GetGuid();
        }

        throw new InvalidOperationException($"approvalRequired event not found in SSE body: {sseBody}");
    }

    private static async Task PumpStreamAsync(Stream stream, StringBuilder buffer, CancellationToken ct)
    {
        var chunk = new byte[4096];
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var read = await stream.ReadAsync(chunk, ct);
                if (read == 0)
                    break;
                lock (buffer)
                    buffer.Append(Encoding.UTF8.GetString(chunk, 0, read));
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static async Task<string> ReadReplayAsync(
        WebApplicationFactory<Program> api,
        string bearerToken,
        string lastEventId)
    {
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/approvals/stream");
        req.Headers.Add("Last-Event-ID", lastEventId);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var sb = new StringBuilder();
        await PumpStreamAsync(await resp.Content.ReadAsStreamAsync(cts.Token), sb, cts.Token);
        return sb.ToString();
    }

    private static string? ExtractFirstEventId(string sseText)
    {
        foreach (var line in sseText.Split('\n'))
        {
            if (line.StartsWith("id:", StringComparison.Ordinal))
                return line[3..].Trim();
        }

        return null;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private sealed class WriteToolSelectingChatClient : IChatClient
    {
        public ChatClientMetadata Metadata { get; } = new("test-write-tool-client");

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Drafted for approval.")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var isPostTool = messages.Any(m => m.Role == ChatRole.Tool || (m.Text?.Contains("paused for approval", StringComparison.OrdinalIgnoreCase) ?? false));
            if (!isPostTool && options?.Tools is { Count: > 0 })
            {
                yield return new ChatResponseUpdate
                {
                    Role = ChatRole.Assistant,
                    Contents =
                    [
                        new FunctionCallContent(
                            "call-1",
                            "create_change_request",
                            new Dictionary<string, object?>
                            {
                                ["assetTag"] = "P-101",
                                ["title"] = "SP-200 sec 4.2",
                                ["summary"] = "Upgrade impeller per SP-200 section 4.2"
                            })
                    ]
                };
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Change request drafted and awaiting approval.");
            }

            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FixedEmbeddingGenerator : IEmbeddingGenerator<string, Embedding<float>>
    {
        public EmbeddingGeneratorMetadata Metadata { get; } = new("test-fixed-embedder");

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var vec = CreateUnitVector();
            var list = values.Select(_ => new Embedding<float>(vec)).ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
