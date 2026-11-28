using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common.Behaviors;
using Hemou.Infrastructure.Audit;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Logs;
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
    public async Task GenAiChatClient_ExceptionPath_NeverLeaksPromptOrDocTextInSpansEventsStatusOrLogs()
    {
        const string sentinelDoc = "SENTINEL_DOCUMENT_BODY_DO_NOT_LEAK_8812";
        var redactor = new RegexAndFieldPiiRedactor(
            Options.Create(new AuditOptions
            {
                EnablePiiRedaction = true,
                PiiPatterns = [SentinelPrompt, sentinelDoc]
            }));

        var exportedSpans = new List<Activity>();
        var exportedLogs = new List<LogRecord>();

        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource(ObservabilityConstants.GenAiActivitySourceName)
            .AddSource("Hemou.Test.Exception")
            .AddProcessor(new SensitiveDataScrubbingProcessor(redactor))
            .AddInMemoryExporter(exportedSpans)
            .Build();

        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddOpenTelemetry(otel =>
            {
                otel.IncludeFormattedMessage = true;
                otel.AddProcessor(new SensitiveLogScrubbingProcessor(redactor));
                otel.AddInMemoryExporter(exportedLogs);
            });
        });
        var logger = loggerFactory.CreateLogger<ObservabilityTelemetryTests>();

        using var instrumented = new ThrowingChatClient(SentinelPrompt)
            .AsBuilder()
            .UseOpenTelemetry(configure: c => c.EnableSensitiveData = false)
            .Build();

        using (var source = new ActivitySource("Hemou.Test.Exception"))
        using (var span = source.StartActivity("chat.exception.test"))
        {
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                instrumented.GetResponseAsync(
                    [
                        new ChatMessage(ChatRole.System, sentinelDoc),
                        new ChatMessage(ChatRole.User, SentinelPrompt)
                    ],
                    new ChatOptions { ModelId = "llama3.2:3b" }));

            // Simulate status, span event, and log recording with the actual sentinel-bearing exception
            span?.SetStatus(ActivityStatusCode.Error, thrown.Message);
            span?.AddEvent(new ActivityEvent("exception", tags: new ActivityTagsCollection
            {
                { "exception.message", thrown.Message }
            }));
            logger.LogError(thrown, "Chat failed: {Detail}", thrown.Message);
        }

        tracerProvider.ForceFlush();
        loggerFactory.Dispose();

        Assert.NotEmpty(exportedSpans);
        foreach (var span in exportedSpans)
        {
            Assert.DoesNotContain(SentinelPrompt, span.StatusDescription ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(sentinelDoc, span.StatusDescription ?? string.Empty, StringComparison.Ordinal);

            foreach (var tag in span.TagObjects)
            {
                var v = tag.Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(SentinelPrompt, v, StringComparison.Ordinal);
                Assert.DoesNotContain(sentinelDoc, v, StringComparison.Ordinal);
            }

            foreach (var evt in span.Events)
            {
                foreach (var attr in evt.Tags)
                {
                    var v = attr.Value?.ToString() ?? string.Empty;
                    Assert.DoesNotContain(SentinelPrompt, v, StringComparison.Ordinal);
                    Assert.DoesNotContain(sentinelDoc, v, StringComparison.Ordinal);
                }
            }
        }

        Assert.NotEmpty(exportedLogs);
        foreach (var log in exportedLogs)
        {
            Assert.DoesNotContain(SentinelPrompt, log.FormattedMessage ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(SentinelPrompt, log.Exception?.ToString() ?? string.Empty, StringComparison.Ordinal);
            Assert.DoesNotContain(sentinelDoc, log.FormattedMessage ?? string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void LogScrubbingProcessor_WithIncludeFormattedMessageFalse_ScrubsNestedInnerExceptionsBodyAndAttributes()
    {
        const string sentinelDoc = "SENTINEL_DOC_INNER_SECRET_9911";
        const string jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.signature123";
        var redactor = new RegexAndFieldPiiRedactor(
            Options.Create(new AuditOptions
            {
                EnablePiiRedaction = true,
                PiiPatterns = [sentinelDoc]
            }));

        var exportedLogs = new List<LogRecord>();
        using var loggerFactory = LoggerFactory.Create(builder =>
        {
            builder.AddOpenTelemetry(otel =>
            {
                otel.IncludeFormattedMessage = false; // production default
                otel.AddProcessor(new SensitiveLogScrubbingProcessor(redactor));
                otel.AddInMemoryExporter(exportedLogs);
            });
        });

        var logger = loggerFactory.CreateLogger<ObservabilityTelemetryTests>();
        var inner = new InvalidOperationException($"Upstream auth Bearer {jwt} leaked {sentinelDoc}");
        var outer = new InvalidOperationException("Benign outer operation failure", inner);

        logger.LogError(outer, "Failed with {Detail} and Bearer {Token}", sentinelDoc, jwt);
        loggerFactory.Dispose();

        var record = Assert.Single(exportedLogs);
        Assert.DoesNotContain(jwt, record.Exception?.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(sentinelDoc, record.Exception?.ToString() ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(jwt, record.Body ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain(sentinelDoc, record.Body ?? string.Empty, StringComparison.Ordinal);

        if (record.Attributes is not null)
        {
            foreach (var attr in record.Attributes)
            {
                var val = attr.Value?.ToString() ?? string.Empty;
                Assert.DoesNotContain(jwt, val, StringComparison.Ordinal);
                Assert.DoesNotContain(sentinelDoc, val, StringComparison.Ordinal);
            }
        }
    }

    private sealed class ThrowingChatClient(string secret) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException($"Provider error: {secret}");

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
