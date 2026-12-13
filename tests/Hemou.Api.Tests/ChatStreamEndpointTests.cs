using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Hemou.Api.Tests.Fakes;
using Hemou.Application.Common;
using Hemou.Application.Retrieval;
using Hemou.Application.Retrieval.Contracts;
using Hemou.Domain.Conversation;
using Hemou.Domain.Retrieval;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hemou.Api.Tests;

public sealed class ChatStreamEndpointTests
{
    private static WebApplicationFactory<Program> CreateChatFactory(HemouApiFactory baseFactory, string? aiEndpoint = null)
    {
        var unitVec = new float[1024];
        unitVec[0] = 1.0f;
        baseFactory.EmbeddingGenerator.GenerateHandler ??= (values, _, _) =>
            Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(
                values.Select(_ => new Embedding<float>(unitVec)).ToList()));

        return baseFactory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Hemou:Chat:MaxToolCallsPerTurn", "0");
            if (!string.IsNullOrWhiteSpace(aiEndpoint))
                b.UseSetting("Hemou:Ai:Endpoint", aiEndpoint);

            b.ConfigureServices(services =>
            {
                services.RemoveAll<IHybridSearchReadStore>();
                services.RemoveAll<IMetadataQueryReadStore>();
                services.RemoveAll<IChunkAclVerifier>();
                services.RemoveAll<IConversationRepository>();
                services.RemoveAll<IUnitOfWork>();
                services.RemoveAll<IIntegrationEventOutbox>();

                services.AddSingleton<IHybridSearchReadStore, InMemoryHybridSearchReadStore>();
                services.AddSingleton<IMetadataQueryReadStore, InMemoryMetadataQueryReadStore>();
                services.AddSingleton<IChunkAclVerifier, InMemoryChunkAclVerifier>();
                services.AddSingleton<IConversationRepository, InMemoryConversationRepository>();
                services.AddSingleton<IUnitOfWork, InMemoryUnitOfWork>();
                services.AddSingleton<IIntegrationEventOutbox, InMemoryOutbox>();
            });
        });
    }

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            TestJwtTokenIssuer.IssueToken("reader-1", ["Reader"], ["engineering"]));
        return client;
    }

    [Fact]
    public async Task Stream_ValidRequest_ReturnsExpectedSseSequenceAndExactJson()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message = "Hi" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        var events = ParseSseEvents(body);

        Assert.Equal(4, events.Count);
        Assert.Equal("delta", events[0].EventType);
        Assert.Equal("delta", events[1].EventType);
        Assert.Equal("citation", events[2].EventType);
        Assert.Equal("done", events[3].EventType);

        using var d0 = JsonDocument.Parse(events[0].Data);
        Assert.Equal("Hello ", d0.RootElement.GetProperty("content").GetString());
        Assert.Equal("llama3.2:3b", d0.RootElement.GetProperty("modelId").GetString());
        Assert.True(Guid.TryParse(d0.RootElement.GetProperty("conversationId").GetString(), out _));

        using var d1 = JsonDocument.Parse(events[1].Data);
        Assert.Equal("Hemou", d1.RootElement.GetProperty("content").GetString());
    }

    [Fact]
    public async Task Stream_NonGuidConversationId_Returns400ValidationProblem()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "conv-1", message = "Hi" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(400, doc.RootElement.GetProperty("status").GetInt32());
        Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("conversationId", out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Stream_EmptyOrWhitespaceMessage_Returns400ValidationProblem(string message)
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal(400, root.GetProperty("status").GetInt32());
        Assert.True(root.TryGetProperty("errors", out var errors));
        var msgErrors = errors.GetProperty("message");
        Assert.Equal(1, msgErrors.GetArrayLength());
        Assert.Equal("Message must be between 1 and 8000 characters.", msgErrors[0].GetString());
    }

    [Fact]
    public async Task Stream_UnknownScope_Returns400ValidationProblem()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message = "Hi", scopes = new[] { "docs", "wiki" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("scopes", out _));
    }

    [Fact]
    public async Task Stream_MessageExceedingMaxLength_Returns400ValidationProblem()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message = new string('a', 8001) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var msgErrors = doc.RootElement.GetProperty("errors").GetProperty("message");
        Assert.Equal("Message must be between 1 and 8000 characters.", msgErrors[0].GetString());
    }

    [Fact]
    public async Task Stream_ProviderFailsBeforeFirstToken_Returns503ProblemDetails()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        baseFactory.ChatClient.StreamHandler = (_, _, _) => ThrowBeforeFirstTokenAsync();
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message = "Hi" });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(503, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("AI provider is unreachable.", doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Stream_ProviderFailsMidStream_EmitsErrorEvent()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        baseFactory.ChatClient.StreamHandler = (_, _, _) => ThrowMidStreamAsync();
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message = "Hi" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var events = ParseSseEvents(await response.Content.ReadAsStringAsync());

        Assert.Equal(2, events.Count);
        Assert.Equal("delta", events[0].EventType);
        Assert.Equal(("error", """{"type":"error","content":"The AI provider stopped responding. Please try again.","modelId":"llama3.2:3b"}"""), events[1]);

        // H3: Even after mid-stream error on first turn, conversation + user message were persisted so follow-up does NOT 404.
        using var d0 = JsonDocument.Parse(events[0].Data);
        var convId = d0.RootElement.GetProperty("conversationId").GetString()!;
        baseFactory.ChatClient.StreamHandler = null;
        using var followUp = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = convId, message = "Follow up" });
        Assert.Equal(HttpStatusCode.OK, followUp.StatusCode);
    }

    [Fact]
    public async Task Stream_ClientCancels_CancelsGracefullyWithoutErrorEvent()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var firstTokenRead = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();

        baseFactory.ChatClient.StreamHandler = (_, _, ct) => CancelableStreamAsync(firstTokenRead, ct);
        using var client = CreateAuthenticatedClient(factory);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat/stream")
        {
            Content = JsonContent.Create(new { conversationId = "", message = "Hi" })
        };

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        var firstLine = await reader.ReadLineAsync(cts.Token);
        Assert.Equal("event: delta", firstLine);

        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (await reader.ReadLineAsync(cts.Token) is not null)
            {
            }
        });
    }

    [Fact]
    public async Task Stream_ClientCancelsOnFirstTurn_PersistsConversationAndUserMessage_FollowUpSucceeds()
    {
        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory);
        using var firstTokenRead = new ManualResetEventSlim(false);
        using var cts = new CancellationTokenSource();

        baseFactory.ChatClient.StreamHandler = (_, _, ct) => CancelableStreamAsync(firstTokenRead, ct);
        using var client = CreateAuthenticatedClient(factory);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/chat/stream")
        {
            Content = JsonContent.Create(new { conversationId = "", message = "First turn question" })
        };

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
        using var reader = new StreamReader(stream);

        string? dataLine = null;
        while (await reader.ReadLineAsync(cts.Token) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                dataLine = line["data: ".Length..];
                break;
            }
        }

        Assert.NotNull(dataLine);
        using var doc = JsonDocument.Parse(dataLine!);
        var convId = doc.RootElement.GetProperty("conversationId").GetString()!;
        Assert.True(Guid.TryParse(convId, out var parsedConvId));

        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (await reader.ReadLineAsync(cts.Token) is not null)
            {
            }
        });

        using (var scope = factory.Services.CreateScope())
        {
            var repo = scope.ServiceProvider.GetRequiredService<IConversationRepository>();
            var saved = await repo.GetAsync(parsedConvId);
            Assert.NotNull(saved);
            Assert.Single(saved!.Messages);
            Assert.Equal("user", saved.Messages[0].Role);
            Assert.Equal("First turn question", saved.Messages[0].Content);
        }

        baseFactory.ChatClient.StreamHandler = null;
        using var followUp = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = convId, message = "Follow-up turn" });
        Assert.Equal(HttpStatusCode.OK, followUp.StatusCode);
    }

    [Fact]
    public async Task Stream_ProviderFailures_NeverExposeInternalEndpointUrl()
    {
        const string internalHost = "internal-ollama.secret.corp";
        const string internalUrl = $"http://{internalHost}:11434";

        using var baseFactory = new HemouApiFactory();
        using var factory = CreateChatFactory(baseFactory, internalUrl);
        baseFactory.ChatClient.StreamHandler = (_, _, _) => ThrowBeforeFirstTokenAsync();
        using var client = CreateAuthenticatedClient(factory);

        using var response = await client.PostAsJsonAsync(
            "/api/chat/stream",
            new { conversationId = "", message = "Hi" });
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain(internalHost, body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(internalUrl, body, StringComparison.OrdinalIgnoreCase);
    }

    private static List<(string EventType, string Data)> ParseSseEvents(string body)
    {
        var result = new List<(string, string)>();
        var blocks = body.Split(["\r\n\r\n", "\n\n"], StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            string? eventType = null;
            string? data = null;
            foreach (var line in block.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.StartsWith("event: ", StringComparison.Ordinal))
                    eventType = line["event: ".Length..];
                else if (line.StartsWith("data: ", StringComparison.Ordinal))
                    data = line["data: ".Length..];
            }

            if (eventType is not null && data is not null)
                result.Add((eventType, data));
        }

        return result;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ThrowBeforeFirstTokenAsync()
    {
        await Task.Yield();
        throw new HttpRequestException("Connection refused");
#pragma warning disable CS0162
        yield break;
#pragma warning restore CS0162
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ThrowMidStreamAsync()
    {
        await Task.Yield();
        yield return new ChatResponseUpdate(ChatRole.Assistant, "First");
        throw new InvalidOperationException("Stream aborted");
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> CancelableStreamAsync(
        ManualResetEventSlim firstTokenSent,
        [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, "First");
        firstTokenSent.Set();
        await Task.Delay(Timeout.Infinite, ct);
    }

    private sealed class InMemoryHybridSearchReadStore : IHybridSearchReadStore
    {
        private static readonly RetrievalCandidate SampleCandidate = new(
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            0,
            "Sample authorized engineering content.",
            new ChunkLocator(PageNumber: 1, SectionPath: "1.0"),
            "Sample Doc",
            "Generic",
            "1",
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
            IReadOnlyCollection<Guid> chunkIds,
            IReadOnlyCollection<string> callerPrincipals,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<Guid>>(chunkIds.ToHashSet());
    }

    private sealed class InMemoryConversationRepository : IConversationRepository
    {
        private readonly Dictionary<Guid, Domain.Conversation.Conversation> _store = [];

        public Task<Domain.Conversation.Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.GetValueOrDefault(id));

        public Task<Domain.Conversation.Conversation?> GetByMessageIdAsync(Guid messageId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_store.Values.FirstOrDefault(c => c.Messages.Any(m => m.Id == messageId)));

        public void Add(Domain.Conversation.Conversation conversation) => _store[conversation.Id] = conversation;
        public void Remove(Domain.Conversation.Conversation conversation) => _store.Remove(conversation.Id);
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
        public IReadOnlyCollection<Hemou.SharedKernel.IDomainEvent> CollectAndClearDomainEvents() => [];
    }
}
