using System.Diagnostics;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Microsoft.Extensions.AI;
using Polly;

namespace Hemou.Infrastructure.Ai;

internal sealed class RoutedEmbeddingGenerator(
    Func<IEmbeddingGenerator<string, Embedding<float>>> innerFactory,
    AdminAiProviderDto provider,
    string sourceName,
    Guid? documentId,
    ResiliencePipeline pipeline,
    Action<ExternalAiIngestionAuditedV1> auditSink) : IEmbeddingGenerator<string, Embedding<float>>
{
    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var result = await pipeline.ExecuteAsync(async ct =>
            {
                var inner = innerFactory();
                return await inner.GenerateAsync(values, options, ct);
            }, cancellationToken);

            sw.Stop();
            auditSink(new ExternalAiIngestionAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                provider.Id,
                provider.Provider,
                provider.Model,
                IngestionAiStage.Embedding.ToString(),
                sourceName,
                documentId,
                result.Usage?.InputTokenCount,
                result.Usage?.OutputTokenCount,
                sw.ElapsedMilliseconds,
                "Allowed",
                null));

            return result;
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
                IngestionAiStage.Embedding.ToString(),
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

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}
