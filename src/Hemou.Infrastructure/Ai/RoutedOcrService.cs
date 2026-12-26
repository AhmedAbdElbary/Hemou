using System.Diagnostics;
using Hemou.Application.Admin;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Knowledge.Ocr;
using Polly;

namespace Hemou.Infrastructure.Ai;

internal sealed class RoutedOcrService(
    IOcrService inner,
    AdminAiProviderDto provider,
    string sourceName,
    Guid? documentId,
    ResiliencePipeline pipeline,
    Action<ExternalAiIngestionAuditedV1> auditSink) : IOcrService
{
    public bool IsEnabled => inner.IsEnabled;

    public async Task<OcrResult> RecognizeAsync(
        Stream content,
        OcrRequest request,
        CancellationToken cancellationToken = default)
    {
        // Buffer stream once so Polly retries can rewind cleanly
        byte[] buffered;
        using (var ms = new MemoryStream())
        {
            await content.CopyToAsync(ms, cancellationToken);
            buffered = ms.ToArray();
        }

        var sw = Stopwatch.StartNew();
        try
        {
            var result = await pipeline.ExecuteAsync(async ct =>
            {
                await using var attemptStream = new MemoryStream(buffered, writable: false);
                return await inner.RecognizeAsync(attemptStream, request, ct);
            }, cancellationToken);

            sw.Stop();
            auditSink(new ExternalAiIngestionAuditedV1(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D"),
                provider.Id,
                provider.Provider,
                provider.Model,
                IngestionAiStage.Ocr.ToString(),
                sourceName,
                documentId,
                null,
                null,
                sw.ElapsedMilliseconds,
                result.Succeeded ? "Allowed" : "Failed",
                result.Succeeded ? null : "ocr_failed"));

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
                IngestionAiStage.Ocr.ToString(),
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
}
