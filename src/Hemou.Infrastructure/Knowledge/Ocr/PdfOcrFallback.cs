using Hemou.Application.Knowledge.Contracts;
using Hemou.Application.Knowledge.Ocr;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Ai;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Ocr;

public sealed class PdfOcrFallback(
    IOcrService ocrService,
    IOptions<OcrOptions> ocrOptions,
    IIngestionAiProviderRouter? router = null)
{
    public bool IsEnabled => ocrService.IsEnabled;

    public async Task<ParseOutcome> TryOcrPdfAsync(
        byte[] pdfBytes,
        ParseRequest request,
        int pageCount,
        IReadOnlyDictionary<string, string> attributes,
        IReadOnlyList<PageLayout> pages,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(request);

        var ctx = IngestionAiContext.Current;
        var activeOcr = router is not null && ctx is not null
            ? await router.ResolveOcrServiceAsync(ctx.ProfileName, ctx.SourceName, ctx.DocumentId, cancellationToken)
            : ocrService;

        if (!activeOcr.IsEnabled)
        {
            return ParseOutcome.NeedsOcr(new ParsedDocument(
                [],
                attributes,
                ["PDF contains no extractable text layer."],
                pages,
                pageCount));
        }

        if (pageCount > ocrOptions.Value.MaxPages)
        {
            return ParseOutcome.Failed(
                $"Scanned PDF page count ({pageCount}) exceeds OCR MaxPages ({ocrOptions.Value.MaxPages}).");
        }

        await using var stream = new MemoryStream(pdfBytes, writable: false);
        var ocrResult = await activeOcr.RecognizeAsync(
            stream,
            new OcrRequest(request.FileName, "application/pdf", pageCount, null),
            cancellationToken);

        if (ocrResult.IsDisabled)
        {
            return ParseOutcome.NeedsOcr(new ParsedDocument(
                [],
                attributes,
                ["PDF contains no extractable text layer."],
                pages,
                pageCount));
        }

        if (!ocrResult.Succeeded)
            return ParseOutcome.Failed(ocrResult.ErrorMessage ?? "OCR fallback failed for scanned PDF.");

        var blocks = ocrResult.Pages
            .Select(p => new ParsedBlock(
                ParsedBlockKind.Paragraph,
                TextSanitizer.Sanitize(p.Text),
                new BlockLocator(PageNumber: p.PageNumber)))
            .Where(b => !string.IsNullOrWhiteSpace(b.Text))
            .ToArray();

        return ParseOutcome.Parsed(new ParsedDocument(blocks, attributes, ["Extracted via OCR fallback."], pages, pageCount));
    }
}
