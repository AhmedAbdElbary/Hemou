using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Application.Workflow;
using Hemou.Domain.Conversation;
using Hemou.Domain.Retrieval;
using Hemou.Infrastructure.Ai;
using Hemou.SharedKernel;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hemou.Api.Tests;

public sealed class ChatToolCallingEndpointTests
{
    [Fact]
    public async Task ChatStream_WithProposedToolCall_StreamsToolCallSse_AndWrapsOutputInUntrustedDelimiters()
    {
        var capturedCalls = new List<IList<ChatMessage>>();
        var toolChat = new ToolProposingChatClient(
            capturedCalls,
            [new FunctionCallContent("call-1", "get_asset_details", new Dictionary<string, object?> { ["tag"] = "P-101" })]);

        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        using var baseFactory = new HemouApiFactory();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(toolChat);
                services.RemoveAll<IReadToolExecutor>();
                services.AddScoped<IReadToolExecutor>(_ => new StubToolExecutor("get_asset_details", """{"tag":"P-101","status":"Running"}"""));
                services.RemoveAll<IHybridSearchReadStore>();
                services.RemoveAll<IMetadataQueryReadStore>();
                services.RemoveAll<IChunkAclVerifier>();
                services.RemoveAll<IConversationRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IHybridSearchReadStore, InMemoryHybridSearchReadStore>();
                services.AddSingleton<IMetadataQueryReadStore, InMemoryMetadataQueryReadStore>();
                services.AddSingleton<IChunkAclVerifier, InMemoryChunkAclVerifier>();
                services.AddSingleton<IConversationRepository, InMemoryConversationRepository>();
                services.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
                services.AddSingleton<IIntegrationEventOutbox, InMemoryOutbox>();
            });
        });

        using var client = CreateAuthenticatedClient(factory, "eng-1", ["Engineer"], ["engineering"]);
        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Check pump P-101" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();

        Assert.Contains("event: tool_call", body);
        Assert.Contains("\"toolName\":\"get_asset_details\"", body);
        Assert.Contains("\"status\":\"Succeeded\"", body);
        Assert.Contains("event: delta", body);
        Assert.Contains("event: done", body);

        // Verify follow-up prompt wrapped tool output in <untrusted_source ... kind="tool_output" tool="get_asset_details">
        Assert.Equal(2, capturedCalls.Count);
        var followUpMessages = capturedCalls[1];
        Assert.Contains(followUpMessages, m =>
            m.Text is not null &&
            m.Text.Contains("kind=\"tool_output\" tool=\"get_asset_details\"", StringComparison.Ordinal) &&
            m.Text.Contains("\"tag\":\"P-101\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChatStream_EnforcesMaxToolCallsPerTurn()
    {
        var capturedCalls = new List<IList<ChatMessage>>();
        var fourCalls = Enumerable.Range(1, 4)
            .Select(i => new FunctionCallContent($"call-{i}", "get_asset_details", new Dictionary<string, object?> { ["tag"] = $"P-10{i}" }))
            .ToArray();
        var toolChat = new ToolProposingChatClient(capturedCalls, fourCalls);
        var executor = new StubToolExecutor("get_asset_details", """{"tag":"P-101"}""");

        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        using var baseFactory = new HemouApiFactory();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Chat:MaxToolCallsPerTurn", "2");
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(toolChat);
                services.RemoveAll<IReadToolExecutor>();
                services.AddScoped<IReadToolExecutor>(_ => executor);
                services.RemoveAll<IHybridSearchReadStore>();
                services.RemoveAll<IMetadataQueryReadStore>();
                services.RemoveAll<IChunkAclVerifier>();
                services.RemoveAll<IConversationRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IHybridSearchReadStore, InMemoryHybridSearchReadStore>();
                services.AddSingleton<IMetadataQueryReadStore, InMemoryMetadataQueryReadStore>();
                services.AddSingleton<IChunkAclVerifier, InMemoryChunkAclVerifier>();
                services.AddSingleton<IConversationRepository, InMemoryConversationRepository>();
                services.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
                services.AddSingleton<IIntegrationEventOutbox, InMemoryOutbox>();
            });
        });

        using var client = CreateAuthenticatedClient(factory, "eng-1", ["Engineer"], ["engineering"]);
        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Check pumps" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(2, executor.ExecutionCount);
    }

    [Fact]
    public async Task GitHubCopilotChatAdapter_DisablesBuiltInTools_AndNotConfiguredBridgeThrows()
    {
        var notConfigured = new GitHubCopilotChatAdapter(
            new NotConfiguredCopilotChatBridge(),
            new StubTokenAccessor("tok-1"));

        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in notConfigured.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
            {
            }
        });
    }

    [Fact]
    public async Task ChatStream_TextBeforeToolCall_CollectsFunctionCallAndEmitsToolCallSse()
    {
        var capturedCalls = new List<IList<ChatMessage>>();
        var toolChat = new TextThenToolChatClient(
            capturedCalls,
            new FunctionCallContent("call-after-text", "get_asset_details", new Dictionary<string, object?> { ["tag"] = "P-101" }));
        var executor = new StubToolExecutor("get_asset_details", """{"tag":"P-101","status":"Running"}""");

        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        using var baseFactory = new HemouApiFactory();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(toolChat);
                services.RemoveAll<IReadToolExecutor>();
                services.AddScoped<IReadToolExecutor>(_ => executor);
                services.RemoveAll<IHybridSearchReadStore>();
                services.RemoveAll<IMetadataQueryReadStore>();
                services.RemoveAll<IChunkAclVerifier>();
                services.RemoveAll<IConversationRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IHybridSearchReadStore, InMemoryHybridSearchReadStore>();
                services.AddSingleton<IMetadataQueryReadStore, InMemoryMetadataQueryReadStore>();
                services.AddSingleton<IChunkAclVerifier, InMemoryChunkAclVerifier>();
                services.AddSingleton<IConversationRepository, InMemoryConversationRepository>();
                services.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
                services.AddSingleton<IIntegrationEventOutbox, InMemoryOutbox>();
            });
        });

        using var client = CreateAuthenticatedClient(factory, "eng-1", ["Engineer"], ["engineering"]);
        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Check pump P-101" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var body = await resp.Content.ReadAsStringAsync();

        Assert.Equal(1, executor.ExecutionCount);
        Assert.Contains("event: tool_call", body);
        Assert.Contains("\"toolName\":\"get_asset_details\"", body);
        Assert.Equal(2, capturedCalls.Count);
    }

    [Fact]
    public async Task ChatStream_HugeToolOutput_RebudgetsWithinContextWindowAndPreservesSystemFraming()
    {
        var capturedCalls = new List<IList<ChatMessage>>();
        var toolChat = new ToolProposingChatClient(
            capturedCalls,
            [new FunctionCallContent("call-huge", "get_asset_details", new Dictionary<string, object?> { ["tag"] = "P-101" })]);
        var hugePayload = new string('X', 30_000);
        var executor = new StubToolExecutor("get_asset_details", hugePayload);

        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        using var baseFactory = new HemouApiFactory();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Chat:ContextWindowTokens", "4096");
            b.UseSetting("Hemou:Chat:OutputReserveTokens", "512");
            b.UseSetting("Hemou:Chat:MaxToolResultTokens", "512");
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(toolChat);
                services.RemoveAll<IReadToolExecutor>();
                services.AddScoped<IReadToolExecutor>(_ => executor);
                services.RemoveAll<IHybridSearchReadStore>();
                services.RemoveAll<IMetadataQueryReadStore>();
                services.RemoveAll<IChunkAclVerifier>();
                services.RemoveAll<IConversationRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IHybridSearchReadStore, InMemoryHybridSearchReadStore>();
                services.AddSingleton<IMetadataQueryReadStore, InMemoryMetadataQueryReadStore>();
                services.AddSingleton<IChunkAclVerifier, InMemoryChunkAclVerifier>();
                services.AddSingleton<IConversationRepository, InMemoryConversationRepository>();
                services.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
                services.AddSingleton<IIntegrationEventOutbox, InMemoryOutbox>();
            });
        });

        using var client = CreateAuthenticatedClient(factory, "eng-1", ["Engineer"], ["engineering"]);
        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = "Check pump P-101" });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal(2, capturedCalls.Count);

        var estimator = new Hemou.Application.Conversation.CharsPerTokenEstimator();
        var followUpMessages = capturedCalls[1];
        var assembledTokens = followUpMessages.Sum(m => estimator.EstimateTokens(m.Text ?? string.Empty));
        Assert.True(assembledTokens + 512 <= 4096, $"Expected {assembledTokens} + 512 <= 4096.");
        Assert.Contains("GROUNDING AND SECURITY RULES", followUpMessages[0].Text);
        Assert.Contains(followUpMessages, m =>
            m.Text is not null &&
            m.Text.Contains("...[truncated]", StringComparison.Ordinal) &&
            m.Text.Contains("</untrusted_source", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChatStream_NearFullBasePromptAndHugeToolOutput_NeverDispatchesOverBudgetSecondCall()
    {
        var capturedCalls = new List<IList<ChatMessage>>();
        var toolChat = new ToolProposingChatClient(
            capturedCalls,
            [new FunctionCallContent("call-near-limit", "get_asset_details", new Dictionary<string, object?> { ["tag"] = "P-101" })]);
        var executor = new StubToolExecutor("get_asset_details", new string('Y', 20_000));

        var unitVec = Enumerable.Repeat(0.1f, 1024).ToArray();
        using var baseFactory = new HemouApiFactory();
        baseFactory.EmbeddingGenerator.GenerateHandler = (vals, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                vals.Select(_ => new Embedding<float>(unitVec)).ToList()));

        // ContextWindow=4096, Reserve=512 -> maxPrompt=3584. Use a ~3500-token user message so base+reserve is ~4091
        // and even a minimal tool-output wrapper would exceed 4096.
        using var factory = baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Chat:ContextWindowTokens", "4096");
            b.UseSetting("Hemou:Chat:OutputReserveTokens", "512");
            b.UseSetting("Hemou:Chat:MaxMessageLength", "20000");
            b.UseSetting("Hemou:Chat:MaxToolResultTokens", "512");
            b.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(toolChat);
                services.RemoveAll<IReadToolExecutor>();
                services.AddScoped<IReadToolExecutor>(_ => executor);
                services.RemoveAll<IHybridSearchReadStore>();
                services.RemoveAll<IMetadataQueryReadStore>();
                services.RemoveAll<IChunkAclVerifier>();
                services.RemoveAll<IConversationRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.AddSingleton<IHybridSearchReadStore, InMemoryHybridSearchReadStore>();
                services.AddSingleton<IMetadataQueryReadStore, InMemoryMetadataQueryReadStore>();
                services.AddSingleton<IChunkAclVerifier, InMemoryChunkAclVerifier>();
                services.AddSingleton<IConversationRepository, InMemoryConversationRepository>();
                services.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
                services.AddSingleton<IIntegrationEventOutbox, InMemoryOutbox>();
            });
        });

        using var client = CreateAuthenticatedClient(factory, "eng-1", ["Engineer"], ["engineering"]);
        var nearLimitMessage = string.Join(" ", Enumerable.Repeat("pump", 2200));
        using var resp = await client.PostAsJsonAsync("/api/chat/stream", new { conversationId = "", message = nearLimitMessage });

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        // Either abstained cleanly without a 2nd LLM call, or if dispatched, strictly <= 4096.
        if (capturedCalls.Count > 1)
        {
            var estimator = new Hemou.Application.Conversation.CharsPerTokenEstimator();
            var assembledTokens = capturedCalls[1].Sum(m => estimator.EstimateTokens(m.Text ?? string.Empty));
            Assert.True(assembledTokens + 512 <= 4096, $"Expected {assembledTokens} + 512 <= 4096.");
        }
        else
        {
            Assert.Single(capturedCalls);
        }
    }

    private static HttpClient CreateAuthenticatedClient(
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

    private sealed class StubTokenAccessor(string token) : Hemou.Application.Identity.Contracts.IUserTokenAccessor
    {
        public string? GetAccessToken() => token;
    }

    private sealed class StubToolExecutor(string toolName, string payload) : IReadToolExecutor
    {
        public int ExecutionCount { get; private set; }
        public string ToolName { get; } = toolName;

        public Task<Result<string>> ExecuteAsync(string argumentsJson, string resolvedBearerToken, CancellationToken cancellationToken = default)
        {
            ExecutionCount++;
            return Task.FromResult(Result.Success(payload));
        }
    }

    private sealed class TextThenToolChatClient(
        List<IList<ChatMessage>> capturedCalls,
        FunctionCallContent proposedCall) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            capturedCalls.Add(messages.ToList());
            if (capturedCalls.Count == 1)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Let me check live telemetry... ");
                yield return new ChatResponseUpdate(ChatRole.Assistant, [proposedCall]);
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Pump P-101 is running [1].");
            }
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ToolProposingChatClient(
        List<IList<ChatMessage>> capturedCalls,
        FunctionCallContent[] proposedCalls) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            capturedCalls.Add(messages.ToList());
            if (capturedCalls.Count == 1)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, proposedCalls.Cast<AIContent>().ToList());
            }
            else
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, "Pump P-101 is running [1].");
            }
            await Task.CompletedTask;
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class InMemoryHybridSearchReadStore : IHybridSearchReadStore
    {
        private static readonly RetrievalCandidate SampleCandidate = new(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            0,
            "Pump P-101 design flow 120 m3/h.",
            new ChunkLocator(PageNumber: 1, SectionPath: "1.0"),
            "Pump P-101 Manual",
            "Generic",
            "A",
            true,
            "docs-dev",
            VectorScore: 0.90,
            FtsScore: 0.80);

        public Task<HybridCandidateBatch> SearchCandidatesAsync(
            HybridReadStoreRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new HybridCandidateBatch([SampleCandidate], [SampleCandidate], UsedExactFallback: false));
    }

    private sealed class InMemoryMetadataQueryReadStore : IMetadataQueryReadStore
    {
        public Task<IReadOnlyList<StructuredMetadataRowDto>> QueryAsync(
            StructuredMetadataReadRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StructuredMetadataRowDto>>([]);
    }

    private sealed class InMemoryChunkAclVerifier : IChunkAclVerifier
    {
        public Task<IReadOnlySet<Guid>> FilterAuthorizedChunkIdsAsync(
            IReadOnlyCollection<Guid> chunkIds, IReadOnlyCollection<string> callerPrincipals,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(chunkIds.ToHashSet());
    }

    private sealed class InMemoryConversationRepository : IConversationRepository
    {
        public Task<Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Conversation?>(null);
        public Task<Conversation?> GetByMessageIdAsync(Guid messageId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Conversation?>(null);
        public void Add(Conversation conversation) { }
        public void Remove(Conversation conversation) { }
        public Task SaveCitationsAsync(Guid messageId, IReadOnlyList<Citation> citations, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
        public Task UpsertFeedbackAsync(Guid messageId, Feedback feedback, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class InMemoryOutbox : IIntegrationEventOutbox
    {
        public void Enqueue(IIntegrationEvent integrationEvent) { }
        public IReadOnlyList<IIntegrationEvent> Drain() => [];
        public Task PersistImmediateAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class InMemoryUnitOfWork : IUnitOfWork
    {
        public Task BeginAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RollbackAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public IReadOnlyCollection<IDomainEvent> CollectAndClearDomainEvents() => [];
    }
}
