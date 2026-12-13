using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Retrieval;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class CodeEndpointsAndImmutableCitationTests(ApiPostgresFixture postgres) : IDisposable
{
    private readonly string _tempRoot = Path.Combine(Path.GetTempPath(), $"hemou-api-code-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            try { Directory.Delete(_tempRoot, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task CodeEndpoints_EnforceAuthAndAcl_SurviveModifyAndDeleteSnapshots_AndStreamCodeCitations()
    {
        var dbName = $"hemou_api_code_{Guid.NewGuid():N}";
        await using (var adminConn = new NpgsqlConnection(postgres.ConnectionString))
        {
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"CREATE DATABASE \"{dbName}\";");
        }
        var connString = new NpgsqlConnectionStringBuilder(postgres.ConnectionString)
        {
            Database = dbName
        }.ConnectionString;

        var workRepo = Path.Combine(_tempRoot, "work");
        var bareRepo = Path.Combine(_tempRoot, "remote.git");
        Directory.CreateDirectory(workRepo);
        Directory.CreateDirectory(bareRepo);

        RunGit(bareRepo, "init --bare --initial-branch=main");
        RunGit(workRepo, "init --initial-branch=main");
        RunGit(workRepo, "config user.email test@hemou.local");
        RunGit(workRepo, "config user.name Test");

        Directory.CreateDirectory(Path.Combine(workRepo, "src"));
        var orderFile = Path.Combine(workRepo, "src", "OrderValidator.cs");
        const string v1Source = """
            namespace Orders;

            /// <summary>Validates customer orders.</summary>
            public sealed class OrderValidator
            {
                public bool ValidateOrder(decimal total) => total > 0m;
            }
            """;
        await File.WriteAllTextAsync(orderFile, v1Source);
        RunGit(workRepo, "add -A");
        RunGit(workRepo, "commit -m v1");
        var c1 = RunGit(workRepo, "rev-parse HEAD").Trim();
        RunGit(workRepo, $"remote add origin \"{bareRepo}\"");
        RunGit(workRepo, "push origin main");

        var fakeChat = new FakeChatClient();
        var fakeEmbed = new FakeEmbeddingGenerator
        {
            GenerateHandler = (values, options, _) =>
            {
                var dims = string.Equals(options?.ModelId, "nomic-embed-text", StringComparison.Ordinal) ? 768 : 1024;
                var list = values.Select(_ =>
                {
                    var vec = new float[dims];
                    vec[0] = 1.0f;
                    return new Embedding<float>(vec);
                }).ToList();
                return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
            }
        };

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionStrings:Hemou", connString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Ingestion:EnableWorker", "false");
            builder.UseSetting("Hemou:Auth:Authority", string.Empty);
            builder.UseSetting("Hemou:Auth:Audience", TestJwtTokenIssuer.Audience);
            builder.UseSetting("Hemou:Auth:ValidIssuers:0", TestJwtTokenIssuer.Issuer);
            builder.UseSetting("Hemou:Auth:RequireHttpsMetadata", "false");
            builder.UseSetting("Hemou:Auth:ClockSkewSeconds", "5");
            builder.UseSetting("Hemou:CodeKnowledge:WorkspaceRoot", Path.Combine(_tempRoot, "ws"));
            builder.UseSetting("Hemou:CodeKnowledge:SnapshotRoot", Path.Combine(_tempRoot, "snaps"));
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:Name", "order-service");
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:RemoteUrl", new Uri(bareRepo).AbsoluteUri);
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:Branch", "main");
            builder.UseSetting("Hemou:CodeKnowledge:Repositories:0:AllowedPrincipals:0", "group:dev");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                services.AddSingleton<IChatClient>(fakeChat);
                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbed);
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.Authority = null;
                    options.Configuration = new OpenIdConnectConfiguration();
                    options.TokenValidationParameters.IssuerSigningKey = TestJwtTokenIssuer.SecurityKey;
                });
            });
        });

        using var adminClient = CreateClient(factory, "admin-1", ["Admin"], ["dev"]);
        using var devClient = CreateClient(factory, "dev-1", ["Reader"], ["dev"]);
        using var outsiderClient = CreateClient(factory, "outsider-1", ["Reader"]);

        // 1. Non-admin sync is 403; unknown repo is 404
        var nonAdminSync = await devClient.PostAsync("/api/code/repositories/order-service/sync", content: null);
        Assert.Equal(HttpStatusCode.Forbidden, nonAdminSync.StatusCode);

        var unknownSync = await adminClient.PostAsync("/api/code/repositories/missing-repo/sync", content: null);
        Assert.Equal(HttpStatusCode.NotFound, unknownSync.StatusCode);

        // 2. Initial sync by Admin
        var sync1Resp = await adminClient.PostAsync("/api/code/repositories/order-service/sync", content: null);
        Assert.Equal(HttpStatusCode.OK, sync1Resp.StatusCode);
        var sync1Json = await sync1Resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Initial", sync1Json.GetProperty("mode").GetString());
        Assert.Equal(c1, sync1Json.GetProperty("commitSha").GetString());
        Assert.Equal(1, sync1Json.GetProperty("filesProcessed").GetInt32());

        // Process outbox so code chunks are indexed in retrieval.chunks
        await ProcessCodeOutboxAsync(factory.Services, connString);

        // 3. GET /api/code/repositories: authorized sees it without allowedPrincipals; unauthorized sees empty
        var devRepos = await devClient.GetFromJsonAsync<JsonElement[]>("/api/code/repositories");
        Assert.NotNull(devRepos);
        Assert.Single(devRepos);
        Assert.Equal("order-service", devRepos[0].GetProperty("name").GetString());
        Assert.False(devRepos[0].TryGetProperty("allowedPrincipals", out _));

        var outsiderRepos = await outsiderClient.GetFromJsonAsync<JsonElement[]>("/api/code/repositories");
        Assert.NotNull(outsiderRepos);
        Assert.Empty(outsiderRepos);

        // 4. GET /api/code/symbols: authorized finds ValidateOrder with citation; unauthorized gets empty
        var allDevSymbols = await devClient.GetFromJsonAsync<JsonElement[]>("/api/code/symbols");
        Assert.NotNull(allDevSymbols);
        Assert.NotEmpty(allDevSymbols);
        var devSymbols = await devClient.GetFromJsonAsync<JsonElement[]>("/api/code/symbols?q=ValidateOrder&kind=Method");
        Assert.NotNull(devSymbols);
        var sym = Assert.Single(devSymbols);
        var citation1 = sym.GetProperty("citation").GetString()!;
        Assert.StartsWith("order-service/src/OrderValidator.cs:L", citation1, StringComparison.Ordinal);
        Assert.EndsWith($"@{c1}", citation1, StringComparison.Ordinal);

        var outsiderSymbols = await outsiderClient.GetFromJsonAsync<JsonElement[]>("/api/code/symbols?q=ValidateOrder");
        Assert.NotNull(outsiderSymbols);
        Assert.Empty(outsiderSymbols);

        // 5. Snapshot access control + path traversal rejection
        var traversalResp = await devClient.GetAsync($"/api/code/snapshots/order-service/{c1}/..%5Csecret.txt");
        Assert.Equal(HttpStatusCode.BadRequest, traversalResp.StatusCode);

        var outsiderSnap = await outsiderClient.GetAsync($"/api/code/snapshots/order-service/{c1}/src/OrderValidator.cs");
        Assert.Equal(HttpStatusCode.NotFound, outsiderSnap.StatusCode);

        // 6. Commit 2 modifies file -> resync -> old c1 snapshot still returns exact v1 lines
        const string v2Source = """
            namespace Orders;

            public sealed class OrderValidator
            {
                public bool ValidateOrder(decimal total) => total > 100m;
            }
            """;
        await File.WriteAllTextAsync(orderFile, v2Source);
        RunGit(workRepo, "add -A");
        RunGit(workRepo, "commit -m v2");
        RunGit(workRepo, "push origin main");

        var sync2Resp = await adminClient.PostAsync("/api/code/repositories/order-service/sync", content: null);
        Assert.Equal(HttpStatusCode.OK, sync2Resp.StatusCode);
        var sync2Json = await sync2Resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Incremental", sync2Json.GetProperty("mode").GetString());
        await ProcessCodeOutboxAsync(factory.Services, connString);

        var snapAfterModify = await devClient.GetAsync($"/api/code/snapshots/order-service/{c1}/src/OrderValidator.cs");
        Assert.Equal(HttpStatusCode.OK, snapAfterModify.StatusCode);
        var snapModifyJson = await snapAfterModify.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("total > 0m", snapModifyJson.GetProperty("content").GetString()!, StringComparison.Ordinal);

        // 7. Chat in explicit code mode returns code citation + persists it in conversation history
        var badModeResp = await devClient.PostAsJsonAsync("/api/chat/stream", new
        {
            conversationId = string.Empty,
            message = "Where is ValidateOrder?",
            mode = "invalid-mode"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badModeResp.StatusCode);

        var chatResp = await devClient.PostAsJsonAsync("/api/chat/stream", new
        {
            conversationId = string.Empty,
            message = "ValidateOrder",
            mode = "code"
        });
        Assert.Equal(HttpStatusCode.OK, chatResp.StatusCode);
        var sseBody = await chatResp.Content.ReadAsStringAsync();
        Assert.Contains("event: citation", sseBody, StringComparison.Ordinal);
        Assert.Contains("order-service/src/OrderValidator.cs:L", sseBody, StringComparison.Ordinal);
        Assert.Contains("\"indexProfile\":\"code\"", sseBody, StringComparison.Ordinal);

        var badScopeResp = await devClient.PostAsJsonAsync("/api/chat/stream", new
        {
            conversationId = string.Empty,
            message = "ValidateOrder",
            scopes = new[] { "wiki" }
        });
        Assert.Equal(HttpStatusCode.BadRequest, badScopeResp.StatusCode);

        var scopedResp = await devClient.PostAsJsonAsync("/api/chat/stream", new
        {
            conversationId = string.Empty,
            message = "ValidateOrder",
            scopes = new[] { "code" }
        });
        Assert.Equal(HttpStatusCode.OK, scopedResp.StatusCode);
        var scopedBody = await scopedResp.Content.ReadAsStringAsync();
        Assert.Contains("order-service/src/OrderValidator.cs:L", scopedBody, StringComparison.Ordinal);
        Assert.Contains("\"indexProfile\":\"code\"", scopedBody, StringComparison.Ordinal);

        var convId = ExtractConversationIdFromSse(sseBody);
        var convDetail = await devClient.GetFromJsonAsync<JsonElement>($"/api/chat/conversations/{convId}");
        var assistantMsg = convDetail.GetProperty("messages").EnumerateArray()
            .First(m => m.GetProperty("role").GetString() == "assistant");
        var persistedCit = assistantMsg.GetProperty("citations")[0];
        Assert.Equal("code", persistedCit.GetProperty("indexProfile").GetString());
        var persistedCodeCit = persistedCit.GetProperty("code");
        Assert.Equal("order-service", persistedCodeCit.GetProperty("repositoryName").GetString());
        Assert.Equal("src/OrderValidator.cs", persistedCodeCit.GetProperty("relativePath").GetString());

        // 8. Commit 3 deletes file -> resync -> old c1 snapshot STILL returns exact v1 lines
        File.Delete(orderFile);
        RunGit(workRepo, "add -A");
        RunGit(workRepo, "commit -m v3-delete");
        RunGit(workRepo, "push origin main");

        var sync3Resp = await adminClient.PostAsync("/api/code/repositories/order-service/sync", content: null);
        Assert.Equal(HttpStatusCode.OK, sync3Resp.StatusCode);
        var sync3Json = await sync3Resp.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, sync3Json.GetProperty("filesRemoved").GetInt32());

        var snapAfterDelete = await devClient.GetAsync($"/api/code/snapshots/order-service/{c1}/src/OrderValidator.cs");
        Assert.Equal(HttpStatusCode.OK, snapAfterDelete.StatusCode);
        var snapDeleteJson = await snapAfterDelete.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains("total > 0m", snapDeleteJson.GetProperty("content").GetString()!, StringComparison.Ordinal);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, string subject, string[] roles, string[]? groups = null)
    {
        var client = factory.CreateClient();
        var token = TestJwtTokenIssuer.IssueToken(subject, roles, groups);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task ProcessCodeOutboxAsync(IServiceProvider services, string connString)
    {
        var consumer = services.GetServices<IOutboxConsumer>()
            .OfType<CodeKnowledgeOutboxConsumer>()
            .Single();

        await using var conn = new NpgsqlConnection(connString);
        await conn.OpenAsync();
        var msgs = (await conn.QueryAsync<OutboxMessageRecord>(
            """
            SELECT id AS Id, event_id AS EventId, event_type AS EventType, schema_version AS SchemaVersion,
                   occurred_at AS OccurredAtUtc, correlation_id AS CorrelationId,
                   attempt_count AS AttemptCount, payload_json::text AS PayloadJson
            FROM hemou_meta.outbox_messages
            WHERE event_type IN ('software_knowledge.code_unit_indexed.v1', 'software_knowledge.code_unit_removed.v1', 'software_knowledge.repository_acl_changed.v1')
            ORDER BY id ASC;
            """)).ToArray();

        foreach (var msg in msgs)
            await consumer.ConsumeAsync(msg);
    }

    private static Guid ExtractConversationIdFromSse(string sseBody)
    {
        foreach (var line in sseBody.Split('\n'))
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal) && line.Contains("conversationId", StringComparison.Ordinal))
            {
                using var doc = JsonDocument.Parse(line["data: ".Length..]);
                if (doc.RootElement.TryGetProperty("conversationId", out var idProp) &&
                    Guid.TryParse(idProp.GetString(), out var id))
                {
                    return id;
                }
            }
        }

        throw new InvalidOperationException("Could not find conversationId in SSE stream.");
    }

    private static string RunGit(string workingDir, string args)
    {
        var psi = new ProcessStartInfo("git", args)
        {
            WorkingDirectory = workingDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi)!;
        var stdout = proc.StandardOutput.ReadToEnd();
        var stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"git {args} failed: {stderr}");
        return stdout;
    }
}
