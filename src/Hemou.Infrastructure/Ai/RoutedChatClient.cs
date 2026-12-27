using System.Diagnostics;
using System.Runtime.CompilerServices;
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
    Func<ExternalAiIngestionAuditedV1, CancellationToken, Task> auditSink) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveMessages = RedactMessages(messages);

        // Durable pre-egress audit: if it cannot be persisted, no external request is made.
        await auditSink(
            ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Extraction, sourceName, documentId, "Allowed", null),
            cancellationToken);

        var sw = Stopwatch.StartNew();
        ChatResponse response;
        try
        {
            response = await pipeline.ExecuteAsync(async ct =>
            {
                var inner = innerFactory();
                return await inner.GetResponseAsync(effectiveMessages, options, ct);
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            await AuditFailureAsync(ex, sw.ElapsedMilliseconds);
            throw;
        }

        sw.Stop();
        await auditSink(
            ExternalAiIngestionAudits.Create(
                provider,
                IngestionAiStage.Extraction,
                sourceName,
                documentId,
                "Succeeded",
                null,
                response.Usage?.InputTokenCount,
                response.Usage?.OutputTokenCount,
                sw.ElapsedMilliseconds),
            CancellationToken.None);

        return response;
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var effectiveMessages = RedactMessages(messages);

        await auditSink(
            ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Extraction, sourceName, documentId, "Allowed", null),
            cancellationToken);

        var sw = Stopwatch.StartNew();
        await using var enumerator = innerFactory()
            .GetStreamingResponseAsync(effectiveMessages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        while (true)
        {
            ChatResponseUpdate update;
            try
            {
                if (!await enumerator.MoveNextAsync())
                    break;
                update = enumerator.Current;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                sw.Stop();
                await AuditFailureAsync(ex, sw.ElapsedMilliseconds);
                throw;
            }

            yield return update;
        }

        sw.Stop();
        await auditSink(
            ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Extraction, sourceName, documentId, "Succeeded", null, latencyMs: sw.ElapsedMilliseconds),
            CancellationToken.None);
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    private IEnumerable<ChatMessage> RedactMessages(IEnumerable<ChatMessage> messages) =>
        piiRedactor is null
            ? messages
            : messages.Select(m => new ChatMessage(m.Role, piiRedactor.RedactText(m.Text ?? string.Empty))).ToArray();

    private Task AuditFailureAsync(Exception ex, long latencyMs) =>
        auditSink(
            ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Extraction, sourceName, documentId, "Failed", ex.GetType().Name, latencyMs: latencyMs),
            CancellationToken.None);
}
