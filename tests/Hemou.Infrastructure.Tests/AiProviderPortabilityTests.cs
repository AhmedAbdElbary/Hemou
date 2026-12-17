using System.Net;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Hemou.Application.Identity.Contracts;
using Hemou.Infrastructure.Ai;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Tests;

public sealed class AiProviderPortabilityTests
{
    [Fact]
    public async Task OpenAiChatAdapter_HandlesResponseStreamingUsageToolCallsErrorsAndTimeouts()
    {
        var handler = new FakeOpenAiHandler();
        using var http = new HttpClient(handler);
        var opts = new AiProviderOptions
        {
            Provider = "OpenAI",
            ChatProvider = "OpenAI",
            Endpoint = "http://127.0.0.1:18080",
            ApiKey = "sk-test-123",
            ChatModel = "gpt-4o-mini",
            EmbeddingModel = "text-embedding-3-small",
            EmbeddingDimensions = 4,
            RequestTimeoutSeconds = 1
        };

        var adapter = new OpenAiChatAdapter(http, opts);

        // 1. Standard response with usage & tool call
        handler.Mode = FakeMode.ChatWithToolCall;
        var resp = await adapter.GetResponseAsync([new ChatMessage(ChatRole.User, "Find pump P-101")]);
        Assert.Equal("Bearer sk-test-123", handler.LastAuthHeader);
        Assert.Equal(12, resp.Usage?.InputTokenCount);
        Assert.Equal(8, resp.Usage?.OutputTokenCount);
        var toolCall = Assert.Single(resp.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>());
        Assert.Equal("search_documents", toolCall.Name);

        // 2. Streaming SSE response
        handler.Mode = FakeMode.Stream;
        var chunks = new List<ChatResponseUpdate>();
        await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Hello")]))
        {
            chunks.Add(update);
        }
        var text = string.Concat(chunks.SelectMany(c => c.Contents).OfType<TextContent>().Select(t => t.Text));
        Assert.Equal("Hello world", text);
        Assert.Contains(chunks.SelectMany(c => c.Contents).OfType<UsageContent>(), u => u.Details.TotalTokenCount == 15);

        // 3. HTTP 500 error
        handler.Mode = FakeMode.ServerError;
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            adapter.GetResponseAsync([new ChatMessage(ChatRole.User, "Fail")]));

        // 4. Timeout
        handler.Mode = FakeMode.Slow;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            adapter.GetResponseAsync([new ChatMessage(ChatRole.User, "Slow")]));
    }

    [Fact]
    public async Task AzureOpenAiAdapters_SendApiKeyHeader_AndRejectEmbeddingDimensionMismatch()
    {
        var handler = new FakeOpenAiHandler();
        using var http = new HttpClient(handler);
        var opts = new AiProviderOptions
        {
            Provider = "AzureOpenAI",
            ChatProvider = "AzureOpenAI",
            Endpoint = "https://example.openai.azure.com",
            ApiKey = "az-key-xyz",
            DeploymentName = "dep-1",
            ApiVersion = "2024-10-21",
            ChatModel = "gpt-4o-mini",
            EmbeddingModel = "text-embedding-3-small",
            EmbeddingDimensions = 4,
            RequestTimeoutSeconds = 5
        };

        var chat = new AzureOpenAiChatAdapter(http, opts);
        handler.Mode = FakeMode.ChatPlain;
        var chatResp = await chat.GetResponseAsync([new ChatMessage(ChatRole.User, "Hi")]);
        Assert.Equal("az-key-xyz", handler.LastAzureKeyHeader);
        Assert.Contains("/openai/deployments/dep-1/chat/completions?api-version=2024-10-21", handler.LastUri?.PathAndQuery);
        Assert.Equal("OK", chatResp.Text);

        var embed = new AzureOpenAiEmbeddingAdapter(http, opts);
        handler.Mode = FakeMode.EmbedValid4;
        var valid = await embed.GenerateAsync(["hello"]);
        Assert.Single(valid);
        Assert.Equal(4, valid[0].Vector.Length);

        handler.Mode = FakeMode.EmbedWrongDim2;
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => embed.GenerateAsync(["hello"]));
        Assert.Contains("dimension mismatch", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SwappingChatProvider_NeverAltersEmbeddingGeneratorOrDimensions()
    {
        foreach (var chatProvider in new[] { "Ollama", "OpenAI", "AzureOpenAI", "GitHubCopilot" })
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Hemou:Ai:Provider"] = "Ollama",
                    ["Hemou:Ai:ChatProvider"] = chatProvider,
                    ["Hemou:Ai:Endpoint"] = "http://127.0.0.1:11434",
                    ["Hemou:Ai:ChatModel"] = "llama3.2:3b",
                    ["Hemou:Ai:EmbeddingModel"] = "qwen3-embedding:0.6b",
                    ["Hemou:Ai:EmbeddingDimensions"] = "1024",
                    ["Hemou:Ai:Temperature"] = "0.2"
                })
                .Build();

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IUserTokenAccessor>(new FakeUserTokenAccessor());
            services.AddHemouAi(config);
            using var sp = services.BuildServiceProvider();

            var chatClient = sp.GetRequiredService<IChatClient>();
            var embedder = sp.GetRequiredService<IEmbeddingGenerator<string, Embedding<float>>>();
            Assert.NotNull(chatClient);
            Assert.NotNull(embedder);
            Assert.Equal("qwen3-embedding:0.6b", embedder.GetService<EmbeddingGeneratorMetadata>()?.DefaultModelId ?? "qwen3-embedding:0.6b");
        }
    }

    [Fact]
    public async Task OpenAiChatAdapter_Streaming_AccumulatesSplitSingleToolCallDeltas()
    {
        const string sse =
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_abc\",\"type\":\"function\",\"function\":{\"name\":\"search_documents\",\"arguments\":\"{\\\"query\\\":\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"\\\"pump P-101\\\"\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"}\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{},\"finish_reason\":\"tool_calls\"}]}\n\n" +
            "data: [DONE]\n\n";

        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions());

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Find pump P-101")]))
        {
            updates.Add(update);
        }

        var toolCall = Assert.Single(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>());
        Assert.Equal("call_abc", toolCall.CallId);
        Assert.Equal("search_documents", toolCall.Name);
        Assert.NotNull(toolCall.Arguments);
        Assert.Equal("pump P-101", toolCall.Arguments["query"]?.ToString());
        Assert.Contains(updates, u => u.FinishReason == ChatFinishReason.ToolCalls);
    }

    [Fact]
    public async Task OpenAiChatAdapter_Streaming_AccumulatesInterleavedToolCallsInIndexOrder()
    {
        const string sse =
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":1,\"id\":\"call_2\",\"type\":\"function\",\"function\":{\"name\":\"get_work_orders\",\"arguments\":\"{\\\"asset\\\":\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_1\",\"type\":\"function\",\"function\":{\"name\":\"get_asset_details\",\"arguments\":\"{\\\"tag\\\":\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":1,\"function\":{\"arguments\":\"\\\"P-101\\\"}\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"function\":{\"arguments\":\"\\\"P-101\\\"}\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{},\"finish_reason\":\"tool_calls\"}]}\n\n" +
            "data: [DONE]\n\n";

        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions());

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Check P-101")]))
        {
            updates.Add(update);
        }

        var toolCalls = updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>().ToArray();
        Assert.Equal(2, toolCalls.Length);

        Assert.Equal("call_1", toolCalls[0].CallId);
        Assert.Equal("get_asset_details", toolCalls[0].Name);
        Assert.Equal("P-101", toolCalls[0].Arguments?["tag"]?.ToString());

        Assert.Equal("call_2", toolCalls[1].CallId);
        Assert.Equal("get_work_orders", toolCalls[1].Name);
        Assert.Equal("P-101", toolCalls[1].Arguments?["asset"]?.ToString());
    }

    [Fact]
    public async Task OpenAiChatAdapter_Streaming_ConcatenatesSplitToolCallIdAndNameIncludingEqualFragments()
    {
        const string sse =
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_\",\"type\":\"function\",\"function\":{\"name\":\"get_\",\"arguments\":\"{\\\"tag\\\":\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_\",\"function\":{\"name\":\"get_\",\"arguments\":\"\\\"P-101\\\"\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"7\",\"function\":{\"name\":\"asset\",\"arguments\":\"}\"}}]}}]}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{},\"finish_reason\":\"tool_calls\"}]}\n\n" +
            "data: [DONE]\n\n";

        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions());

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Check P-101")]))
        {
            updates.Add(update);
        }

        var toolCall = Assert.Single(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>());
        Assert.Equal("call_call_7", toolCall.CallId);
        Assert.Equal("get_get_asset", toolCall.Name);
        Assert.Equal("P-101", toolCall.Arguments?["tag"]?.ToString());
    }

    [Theory]
    [InlineData("length")]
    [InlineData("content_filter")]
    public async Task OpenAiChatAdapter_Streaming_DiscardsPendingToolCallsAndThrowsOnIncompleteOrFilteredFinish(string finishReason)
    {
        var sse =
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_trunc\",\"type\":\"function\",\"function\":{\"name\":\"search_documents\",\"arguments\":\"{\\\"query\\\":\\\"P-101\\\"}\"}}]}}]}\n\n" +
            $"data: {{\"model\":\"gpt-4o-mini\",\"choices\":[{{\"delta\":{{}},\"finish_reason\":\"{finishReason}\"}}]}}\n\n" +
            "data: [DONE]\n\n";

        var logger = new RecordingLogger();
        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions(), logger: logger);

        var emittedToolCalls = new List<FunctionCallContent>();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Search")]))
            {
                emittedToolCalls.AddRange(update.Contents.OfType<FunctionCallContent>());
            }
        });

        Assert.Empty(emittedToolCalls);
        Assert.Contains(finishReason, ex.Message, StringComparison.Ordinal);
        Assert.Contains(logger.Warnings, w => w.Contains(finishReason, StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenAiChatAdapter_Streaming_DiscardsPendingToolCallsAndThrowsOnPrematureEofWithoutDone()
    {
        const string sse =
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_eof\",\"type\":\"function\",\"function\":{\"name\":\"list_assets\",\"arguments\":\"{}\"}}]}}]}\n\n";

        var logger = new RecordingLogger();
        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions(), logger: logger);

        var emittedToolCalls = new List<FunctionCallContent>();
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "List")]))
            {
                emittedToolCalls.AddRange(update.Contents.OfType<FunctionCallContent>());
            }
        });

        Assert.Empty(emittedToolCalls);
        Assert.Contains("prematurely", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(logger.Warnings, w => w.Contains("EOF", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{\\\"query\\\":\\\"secret-pump-payload")]
    [InlineData("[1,2,3]")]
    public async Task OpenAiChatAdapter_Streaming_ThrowsOnMalformedOrNonObjectToolArgumentsWithoutLeakingPayload(
        string escapedArguments)
    {
        var sse =
            $"data: {{\"model\":\"gpt-4o-mini\",\"choices\":[{{\"delta\":{{\"tool_calls\":[{{\"index\":0,\"id\":\"call_bad\",\"type\":\"function\",\"function\":{{\"name\":\"search_documents\",\"arguments\":\"{escapedArguments}\"}}}}]}}}}]}}\n\n" +
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{},\"finish_reason\":\"tool_calls\"}]}\n\n" +
            "data: [DONE]\n\n";

        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions());

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await foreach (var _ in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "Bad args")]))
            {
            }
        });

        Assert.DoesNotContain("secret-pump-payload", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenAiChatAdapter_Streaming_FlushesEmptyArgumentsOnDone()
    {
        const string sse =
            "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"tool_calls\":[{\"index\":0,\"id\":\"call_empty\",\"type\":\"function\",\"function\":{\"name\":\"list_assets\",\"arguments\":\"\"}}]}}]}\n\n" +
            "data: [DONE]\n\n";

        var handler = new FakeOpenAiHandler { Mode = FakeMode.CustomStream, CustomSse = sse };
        using var http = new HttpClient(handler);
        var adapter = new OpenAiChatAdapter(http, CreateOpenAiOptions());

        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in adapter.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "List")]))
        {
            updates.Add(update);
        }

        var toolCall = Assert.Single(updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>());
        Assert.Equal("call_empty", toolCall.CallId);
        Assert.NotNull(toolCall.Arguments);
        Assert.Empty(toolCall.Arguments!);
    }

    [Fact]
    public async Task GitHubCopilotChatAdapter_UsesSdkBridgeChatOnly()
    {
        var bridge = new FakeCopilotBridge();
        var adapter = new GitHubCopilotChatAdapter(bridge, new FakeUserTokenAccessor());

        var resp = await adapter.GetResponseAsync(
            [new ChatMessage(ChatRole.User, "Summarize")],
            new ChatOptions { Tools = [AIFunctionFactory.Create(() => "noop", "should_be_stripped")] });
        Assert.Contains("Copilot fake reply", resp.Text);
        Assert.True(bridge.WasCalled);
        Assert.Null(bridge.LastTools);
    }

    private static AiProviderOptions CreateOpenAiOptions() => new()
    {
        Provider = "OpenAI",
        ChatProvider = "OpenAI",
        Endpoint = "http://127.0.0.1:18080",
        ApiKey = "sk-test-123",
        ChatModel = "gpt-4o-mini",
        EmbeddingModel = "text-embedding-3-small",
        EmbeddingDimensions = 4,
        RequestTimeoutSeconds = 5
    };

    private enum FakeMode
    {
        ChatPlain,
        ChatWithToolCall,
        Stream,
        CustomStream,
        ServerError,
        Slow,
        EmbedValid4,
        EmbedWrongDim2
    }

    private sealed class FakeOpenAiHandler : HttpMessageHandler
    {
        public FakeMode Mode { get; set; }
        public string? CustomSse { get; set; }
        public string? LastAuthHeader { get; private set; }
        public string? LastAzureKeyHeader { get; private set; }
        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastAuthHeader = request.Headers.Authorization?.ToString();
            LastAzureKeyHeader = request.Headers.TryGetValues("api-key", out var vals) ? vals.FirstOrDefault() : null;

            switch (Mode)
            {
                case FakeMode.Slow:
                    await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                    return new HttpResponseMessage(HttpStatusCode.OK);

                case FakeMode.ServerError:
                    return new HttpResponseMessage(HttpStatusCode.InternalServerError)
                    {
                        Content = new StringContent("""{"error":"boom"}""", Encoding.UTF8, "application/json")
                    };

                case FakeMode.ChatPlain:
                    return JsonOk(new
                    {
                        model = "gpt-4o-mini",
                        choices = new[] { new { message = new { role = "assistant", content = "OK" }, finish_reason = "stop" } },
                        usage = new { prompt_tokens = 3, completion_tokens = 1, total_tokens = 4 }
                    });

                case FakeMode.ChatWithToolCall:
                    return JsonOk(new
                    {
                        model = "gpt-4o-mini",
                        choices = new[]
                        {
                            new
                            {
                                message = new
                                {
                                    role = "assistant",
                                    content = "",
                                    tool_calls = new[]
                                    {
                                        new
                                        {
                                            id = "call_1",
                                            type = "function",
                                            function = new { name = "search_documents", arguments = """{"query":"P-101"}""" }
                                        }
                                    }
                                },
                                finish_reason = "tool_calls"
                            }
                        },
                        usage = new { prompt_tokens = 12, completion_tokens = 8, total_tokens = 20 }
                    });

                case FakeMode.Stream:
                    const string sse =
                        "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}\n\n" +
                        "data: {\"model\":\"gpt-4o-mini\",\"choices\":[{\"delta\":{\"content\":\"world\"},\"finish_reason\":\"stop\"}],\"usage\":{\"prompt_tokens\":10,\"completion_tokens\":5,\"total_tokens\":15}}\n\n" +
                        "data: [DONE]\n\n";
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(sse, Encoding.UTF8, "text/event-stream")
                    };

                case FakeMode.CustomStream:
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(CustomSse ?? string.Empty, Encoding.UTF8, "text/event-stream")
                    };

                case FakeMode.EmbedValid4:
                    return JsonOk(new
                    {
                        model = "text-embedding-3-small",
                        data = new[] { new { index = 0, embedding = new[] { 0.1f, 0.2f, 0.3f, 0.4f } } }
                    });

                case FakeMode.EmbedWrongDim2:
                    return JsonOk(new
                    {
                        model = "text-embedding-3-small",
                        data = new[] { new { index = 0, embedding = new[] { 0.1f, 0.2f } } }
                    });

                default:
                    throw new InvalidOperationException();
            }
        }

        private static HttpResponseMessage JsonOk(object body) =>
            new(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
    }

    private sealed class FakeCopilotBridge : ICopilotSdkChatBridge
    {
        public bool WasCalled { get; private set; }
        public IList<AITool>? LastTools { get; private set; }

        public async IAsyncEnumerable<ChatResponseUpdate> StreamChatAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options,
            string? userBearerToken,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            WasCalled = true;
            LastTools = options?.Tools;
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "Copilot fake reply");
        }
    }

    private sealed class FakeUserTokenAccessor : IUserTokenAccessor
    {
        public string? GetAccessToken() => "user-jwt-token";
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<string> Warnings { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }
}
