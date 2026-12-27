using System.Diagnostics;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Infrastructure.Security;
using Microsoft.Extensions.AI;
using Polly;

namespace Hemou.Infrastructure.Ai;

internal sealed class RoutedEmbeddingGenerator(
    Func<IEmbeddingGenerator<string, Embedding<float>>> innerFactory,
    AdminAiProviderDto provider,
    string sourceName,
    Guid? documentId,
    ResiliencePipeline pipeline,
    Func<ExternalAiIngestionAuditedV1, CancellationToken, Task> auditSink,
    ExternalEgressPiiRedactor? piiRedactor = null) : IEmbeddingGenerator<string, Embedding<float>>
{
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var inputs = piiRedactor is null
            ? values.ToArray()
            : values.Select(piiRedactor.Redact).ToArray();

        // Durable pre-egress audit: if it cannot be persisted, no external request is made.
        await auditSink(
            ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Embedding, sourceName, documentId, "Allowed", null),
            cancellationToken);

        var sw = Stopwatch.StartNew();
        GeneratedEmbeddings<Embedding<float>> result;
        try
        {
            result = await pipeline.ExecuteAsync(async ct =>
            {
                var inner = innerFactory();
                return await inner.GenerateAsync(inputs, options, ct);
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            await auditSink(
                ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Embedding, sourceName, documentId, "Failed", ex.GetType().Name, latencyMs: sw.ElapsedMilliseconds),
                CancellationToken.None);
            throw;
        }

        sw.Stop();
        await auditSink(
            ExternalAiIngestionAudits.Create(
                provider,
                IngestionAiStage.Embedding,
                sourceName,
                documentId,
                "Succeeded",
                null,
                result.Usage?.InputTokenCount,
                result.Usage?.OutputTokenCount,
                sw.ElapsedMilliseconds),
            CancellationToken.None);

        return result;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
