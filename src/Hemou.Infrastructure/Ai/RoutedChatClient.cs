using System.Diagnostics;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Microsoft.Extensions.AI;
using Polly;

namespace Hemou.Infrastructure.Ai;

internal sealed class RoutedChatClient(
    Func<IChatClient> innerFactory,
    AdminAiProviderDto provider,
    string sourceName,
    Guid? documentId,
    ResiliencePipeline pipeline,
    IPiiRedactor? piiRedactor,
    Action<ExternalAiIngestionAuditedV1> auditSink) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveMessages = piiRedactor is null
            ? messages
            : messages.Select(m => new ChatMessage(m.Role, piiRedactor.RedactText(m.Text ?? string.Empty))).ToArray();

        var sw = Stopwatch.StartNew();
        try
        {
            var response = await pipeline.ExecuteAsync(async ct =>
            {
                var inner = innerFactory();
                return await inner.GetResponseAsync(effectiveMessages, options, ct);
            }, cancellationToken);

            sw.Stop();
            auditSink(new ExternalAiIngestionAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                provider.Id,
                provider.Provider,
                provider.Model,
                IngestionAiStage.Extraction.ToString(),
                sourceName,
                documentId,
                response.Usage?.InputTokenCount,
                response.Usage?.OutputTokenCount,
                sw.ElapsedMilliseconds,
                "Allowed",
                null));

            return response;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            auditSink(new ExternalAiIngestionAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                provider.Id,
                provider.Provider,
                provider.Model,
                IngestionAiStage.Extraction.ToString(),
                sourceName,
                documentId,
                null,
                null,
                sw.ElapsedMilliseconds,
                "Failed",
                ex.GetType().Name));
            throw;
        }
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveMessages = piiRedactor is null
            ? messages
            : messages.Select(m => new ChatMessage(m.Role, piiRedactor.RedactText(m.Text ?? string.Empty))).ToArray();

        return innerFactory().GetStreamingResponseAsync(effectiveMessages, options, cancellationToken);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
