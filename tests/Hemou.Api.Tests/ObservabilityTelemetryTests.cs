using System.Diagnostics;
using Hemou.Application.Common.Behaviors;
using Microsoft.Extensions.AI;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Hemou.Api.Tests;

public sealed class ObservabilityTelemetryTests
{
    private const string SentinelPrompt = "SENTINEL_PROMPT_SECRET_DO_NOT_LEAK_42";
    private const string SentinelResponse = "SENTINEL_RESPONSE_SECRET_DO_NOT_LEAK_99";

    [Fact]
    public async Task GenAiChatClient_EmitsGenAiAttributes_WithZeroContentLeak_WhenCaptureGenAiContentFalse()
    {
        var exported = new List<Activity>();
        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource(ObservabilityConstants.GenAiActivitySourceName)
            .AddSource(ObservabilityConstants.ActivitySourceName)
            .AddProcessor<SensitiveDataScrubbingProcessor>()
            .AddInMemoryExporter(exported)
            .Build();

        var inner = new FakeTokenReportingChatClient(SentinelResponse);
        using var instrumented = inner
            .AsBuilder()
            .UseOpenTelemetry(configure: c => c.EnableSensitiveData = false)
            .Build();

        var response = await instrumented.GetResponseAsync(
            [new ChatMessage(ChatRole.User, SentinelPrompt)],
            new ChatOptions { ModelId = "llama3.2:3b" });

        Assert.Equal(SentinelResponse, response.Text);
        tracerProvider.ForceFlush();

        Assert.NotEmpty(exported);
        var genAiSpan = exported.First(a => a.Source.Name == ObservabilityConstants.GenAiActivitySourceName);
        var tags = genAiSpan.TagObjects.ToDictionary(t => t.Key, t => t.Value?.ToString() ?? string.Empty);

        Assert.Contains("gen_ai.operation.name", tags.Keys);
        Assert.Equal("llama3.2:3b", tags.GetValueOrDefault("gen_ai.request.model"));
        Assert.Equal("15", tags.GetValueOrDefault("gen_ai.usage.input_tokens"));
        Assert.Equal("25", tags.GetValueOrDefault("gen_ai.usage.output_tokens"));

        // Sentinel prompt and response must NEVER appear in tags or events
        foreach (var kv in tags)
        {
            Assert.DoesNotContain(SentinelPrompt, kv.Value, StringComparison.Ordinal);
            Assert.DoesNotContain(SentinelResponse, kv.Value, StringComparison.Ordinal);
        }
        foreach (var evt in genAiSpan.Events)
        {
            foreach (var attr in evt.Tags)
            {
                var v = attr.Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(SentinelPrompt, v, StringComparison.Ordinal);
                Assert.DoesNotContain(SentinelResponse, v, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void SensitiveDataScrubbingProcessor_RedactsHeadersAndJwtTokens()
    {
        var exported = new List<Activity>();
        using var source = new ActivitySource("Hemou.Test.Scrub");
        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource("Hemou.Test.Scrub")
            .AddProcessor<SensitiveDataScrubbingProcessor>()
            .AddInMemoryExporter(exported)
            .Build();

        using (var activity = source.StartActivity("http.test"))
        {
            activity?.SetTag("http.request.header.authorization", "Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.signature123");
            activity?.SetTag("http.request.header.cookie", "session=abc123");
            activity?.SetTag("custom.note", "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.signature123");
            activity?.SetTag("safe.tag", "ok");
        }

        tracerProvider.ForceFlush();
        var span = Assert.Single(exported);
        var tags = span.TagObjects.ToDictionary(t => t.Key, t => t.Value?.ToString());

        Assert.Equal("[REDACTED]", tags["http.request.header.authorization"]);
        Assert.Equal("[REDACTED]", tags["http.request.header.cookie"]);
        Assert.Equal("[REDACTED]", tags["custom.note"]);
        Assert.Equal("ok", tags["safe.tag"]);
    }

    [Fact]
    public async Task GenAiChatClient_ExceptionPath_NeverLeaksPromptOrDocTextInSpans()
    {
        const string sentinelDoc = "SENTINEL_DOCUMENT_BODY_DO_NOT_LEAK_8812";
        var exported = new List<Activity>();
        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource(ObservabilityConstants.GenAiActivitySourceName)
            .AddProcessor<SensitiveDataScrubbingProcessor>()
            .AddInMemoryExporter(exported)
            .Build();

        using var instrumented = new ThrowingChatClient(SentinelPrompt)
            .AsBuilder()
            .UseOpenTelemetry(configure: c => c.EnableSensitiveData = false)
            .Build();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            instrumented.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, sentinelDoc),
                    new ChatMessage(ChatRole.User, SentinelPrompt)
                ],
                new ChatOptions { ModelId = "llama3.2:3b" }));

        tracerProvider.ForceFlush();
        Assert.NotEmpty(exported);
        foreach (var span in exported)
        {
            foreach (var tag in span.TagObjects)
            {
                var v = tag.Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(SentinelPrompt, v, StringComparison.Ordinal);
                Assert.DoesNotContain(sentinelDoc, v, StringComparison.Ordinal);
            }
        }
    }

    private sealed class ThrowingChatClient(string secret) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException($"Provider error without leaking {secret[..0]}");

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeTokenReportingChatClient(string reply) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var resp = new ChatResponse(new ChatMessage(ChatRole.Assistant, reply))
            {
                ModelId = options?.ModelId ?? "llama3.2:3b",
                Usage = new UsageDetails
                {
                    InputTokenCount = 15,
                    OutputTokenCount = 25,
                    TotalTokenCount = 40
                }
            };
            return Task.FromResult(resp);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }
}
