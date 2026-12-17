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
    Func<ExternalAiIngestionAuditedV1, CancellationToken, Task> auditSink) : IOcrService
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

        // Durable pre-egress audit: if it cannot be persisted, no external request is made.
        await auditSink(
            ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Ocr, sourceName, documentId, "Allowed", null),
            cancellationToken);

        var sw = Stopwatch.StartNew();
        OcrResult result;
        try
        {
            result = await pipeline.ExecuteAsync(async ct =>
            {
                await using var attemptStream = new MemoryStream(buffered, writable: false);
                return await inner.RecognizeAsync(attemptStream, request, ct);
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            await auditSink(
                ExternalAiIngestionAudits.Create(provider, IngestionAiStage.Ocr, sourceName, documentId, "Failed", ex.GetType().Name, latencyMs: sw.ElapsedMilliseconds),
                CancellationToken.None);
            throw;
        }

        sw.Stop();
        await auditSink(
            ExternalAiIngestionAudits.Create(
                provider,
                IngestionAiStage.Ocr,
                sourceName,
                documentId,
                result.Succeeded ? "Succeeded" : "Failed",
                result.Succeeded ? null : "ocr_failed",
                latencyMs: sw.ElapsedMilliseconds),
            CancellationToken.None);

        return result;
    }
}
