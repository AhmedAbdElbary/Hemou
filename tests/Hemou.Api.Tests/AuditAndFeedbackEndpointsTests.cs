using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Conversation;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Outbox;
using Hemou.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Hemou.Api.Tests;

[Collection(ApiPostgresCollection.Name)]
public sealed class AuditAndFeedbackEndpointsTests(ApiPostgresFixture postgres)
{
    [Theory]
    [InlineData("Reader")]
    [InlineData("Engineer")]
    [InlineData("DocumentController")]
    [InlineData("Approver")]
    public async Task AuditEndpoints_NonAdminRoles_Return403(string role)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken($"user-{role.ToLowerInvariant()}", [role]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        foreach (var path in new[] { "/api/audit", "/api/audit/export?format=json", "/api/audit/export?format=csv", "/api/audit/verify" })
        {
            using var resp = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
        }
    }

    [Fact]
    public async Task AuditEndpoints_AdminRole_CanListExportAndVerify()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var token = TestJwtTokenIssuer.IssueToken("admin-1", ["Admin"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var listResp = await client.GetAsync("/api/audit");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        using var csvResp = await client.GetAsync("/api/audit/export?format=csv");
        Assert.Equal(HttpStatusCode.OK, csvResp.StatusCode);
        Assert.Equal("text/csv", csvResp.Content.Headers.ContentType?.MediaType);
        var csv = await csvResp.Content.ReadAsStringAsync();
        Assert.Contains("sequence_number,id,occurred_at_utc", csv, StringComparison.Ordinal);

        using var jsonResp = await client.GetAsync("/api/audit/export?format=json");
        Assert.Equal(HttpStatusCode.OK, jsonResp.StatusCode);
        Assert.Equal("application/json", jsonResp.Content.Headers.ContentType?.MediaType);

        using var badFormatResp = await client.GetAsync("/api/audit/export?format=xml");
        Assert.Equal(HttpStatusCode.BadRequest, badFormatResp.StatusCode);

        using var verifyResp = await client.GetAsync("/api/audit/verify");
        Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
    }

    [Fact]
    public async Task FeedbackEndpoint_PersistsAssistantFeedback_AndRejectsInvalidRating()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = ConfigureFactory(baseFactory);
        using var client = factory.CreateClient();

        var userSub = "reader-feedback-1";
        var ownerPrincipal = $"user:{userSub}";
        var token = TestJwtTokenIssuer.IssueToken(userSub, ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Seed conversation + assistant message via repository
        Guid assistantMsgId;
        using (var scope = factory.Services.CreateScope())
        {
            var uow = scope.ServiceProvider.GetRequiredService<Hemou.Application.Common.IUnitOfWork>();
            var repo = scope.ServiceProvider.GetRequiredService<IConversationRepository>();
            await uow.BeginAsync();
            var conv = Conversation.Create(Guid.NewGuid(), ownerPrincipal, "Feedback test");
            conv.AppendUserMessage(ownerPrincipal, Guid.NewGuid(), "What is the valve pressure?");
            var chunkId = Guid.NewGuid();
            var assistantMsg = conv.AppendAssistantMessage(
                ownerPrincipal,
                Guid.NewGuid(),
                "The valve pressure is 10 bar.",
                [new Citation(chunkId, Guid.NewGuid(), "Doc 1", null, "A", "1.1", 1, null, null, null, null, "10 bar")],
                new HashSet<Guid> { chunkId });
            assistantMsgId = assistantMsg.Id;
            repo.Add(conv);
            await uow.SaveChangesAsync();
            await uow.CommitAsync();
        }

        // Invalid rating -> 400
        using var badResp = await client.PostAsJsonAsync(
            $"/api/chat/messages/{assistantMsgId}/feedback",
            new { rating = "InvalidRating", reasonTag = "wrong" });
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        // Valid rating -> 200
        using var okResp = await client.PostAsJsonAsync(
            $"/api/chat/messages/{assistantMsgId}/feedback",
            new { rating = "ThumbsUp", reasonTag = "accurate", comment = "Clear citation" });
        Assert.Equal(HttpStatusCode.OK, okResp.StatusCode);

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        var count = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM conversation.message_feedback WHERE message_id = @msgId AND rating = 'ThumbsUp';",
            new { msgId = assistantMsgId });
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ChatStream_EmitsChatTurnCompletedV1_WithNonEmptyMatchingUserMessageId()
    {
        var chunkId = Guid.NewGuid();
        var docId = Guid.NewGuid();
        var userSub = "reader-turn-audit";
        var ownerPrincipal = $"user:{userSub}";

        using var baseFactory = new HemouApiFactory();
        var unitVec = new float[1024];
        unitVec[0] = 1.0f;
        baseFactory.EmbeddingGenerator.GenerateHandler = (values, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                values.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Chat:MaxToolCallsPerTurn", "0");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IHybridSearchReadStore>(new SingleHitSearchReadStore(chunkId, docId));
                services.AddSingleton<IChunkAclVerifier>(new AllowAllAclVerifier());
            });
        });

        using var client = factory.CreateClient();
        var token = TestJwtTokenIssuer.IssueToken(userSub, ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            message = "What pressure does pump P-101 operate at?"
        });
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        _ = await resp.Content.ReadAsStringAsync();

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        var payloadJson = await conn.QuerySingleOrDefaultAsync<string>(
            """
            SELECT payload_json::text
            FROM hemou_meta.outbox_messages
            WHERE event_type = 'ChatTurnCompleted'
              AND payload_json->>'ActorPrincipal' = @Actor
            ORDER BY id DESC
            LIMIT 1;
            """,
            new { Actor = ownerPrincipal });

        Assert.NotNull(payloadJson);
        var evt = System.Text.Json.JsonSerializer.Deserialize<ChatTurnCompletedV1>(payloadJson);
        Assert.NotNull(evt);
        Assert.NotEqual(Guid.Empty, evt.UserMessageId);

        var userMsgExists = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM conversation.messages WHERE id = @Id AND role = 'user';",
            new { Id = evt.UserMessageId });
        Assert.Equal(1, userMsgExists);
    }

    [Fact]
    public async Task SentinelExceptionPath_NeverLeaksPromptIntoLogsProblemDetailsOutboxOrAudit()
    {
        const string sentinelPrompt = "SENTINEL_EXCEPTION_PROMPT_SECRET_7744";
        var logSink = new ConcurrentQueue<string>();

        using var baseFactory = new HemouApiFactory();
        var unitVec = new float[1024];
        unitVec[0] = 1.0f;
        baseFactory.EmbeddingGenerator.GenerateHandler = (values, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                values.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
            builder.UseSetting("Hemou:Audit:EnablePiiRedaction", "true");
            builder.UseSetting("Hemou:Audit:PiiPatterns:0", sentinelPrompt);
            builder.ConfigureLogging(logging => logging.AddProvider(new CapturingLoggerProvider(logSink)));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IHybridSearchReadStore>(new ThrowingSearchReadStore(sentinelPrompt));
            });
        });

        using var client = factory.CreateClient();
        var token = TestJwtTokenIssuer.IssueToken("reader-sentinel", ["Reader"]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new
        {
            message = sentinelPrompt
        });

        var body = await resp.Content.ReadAsStringAsync();
        Assert.DoesNotContain(sentinelPrompt, body, StringComparison.Ordinal);

        foreach (var logLine in logSink)
            Assert.DoesNotContain(sentinelPrompt, logLine, StringComparison.Ordinal);

        await using var conn = new NpgsqlConnection(postgres.ConnectionString);
        await conn.OpenAsync();
        var outboxLeaks = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM hemou_meta.outbox_messages WHERE payload_json::text LIKE @Pattern;",
            new { Pattern = $"%{sentinelPrompt}%" });
        Assert.Equal(0, outboxLeaks);

        var auditLeaks = await conn.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.audit_payloads WHERE redacted_payload_json::text LIKE @Pattern;",
            new { Pattern = $"%{sentinelPrompt}%" });
        Assert.Equal(0, auditLeaks);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> ConfigureFactory(HemouApiFactory baseFactory) =>
        baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:Hemou", postgres.ConnectionString);
            builder.UseSetting("Hemou:Persistence:RunMigrationsOnStartup", "true");
        });

    private sealed class SingleHitSearchReadStore(Guid chunkId, Guid docId) : IHybridSearchReadStore
    {
        public Task<HybridCandidateBatch> SearchCandidatesAsync(
            HybridReadStoreRequest request,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<RetrievalCandidate> hits =
            [
                new RetrievalCandidate(
                    chunkId,
                    docId,
                    0,
                    "Pump P-101 operates at 10 bar.",
                    new ChunkLocator(PageNumber: 1, SectionPath: "1.1"),
                    "Pump Runbook",
                    "Generic",
                    "A",
                    true,
                    "docs-dev",
                    VectorScore: 0.95,
                    FtsScore: 0.90)
            ];
            return Task.FromResult(new HybridCandidateBatch(hits, hits, false));
        }
    }

    private sealed class AllowAllAclVerifier : IChunkAclVerifier
    {
        public Task<IReadOnlySet<Guid>> FilterAuthorizedChunkIdsAsync(
            IReadOnlyCollection<Guid> chunkIds,
            IReadOnlyCollection<string> callerPrincipals,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(chunkIds.ToHashSet());
    }

    private sealed class ThrowingSearchReadStore(string sentinel) : IHybridSearchReadStore
    {
        public Task<HybridCandidateBatch> SearchCandidatesAsync(
            HybridReadStoreRequest request,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException($"Simulated retrieval failure: {sentinel}");
    }

    private sealed class CapturingLoggerProvider(ConcurrentQueue<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink);
        public void Dispose() { }

        private sealed class CapturingLogger(ConcurrentQueue<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var rendered = formatter(state, exception);
                if (exception is not null)
                    rendered = $"{rendered} | {exception}";
                sink.Enqueue(rendered);
            }
        }
    }
}
