using System.Text.RegularExpressions;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Ocr;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Exceptions;

namespace Hemou.Infrastructure.Knowledge.Parsing;

public sealed partial class PdfPigDocumentParser(
    IOptions<ParsingOptions> parsingOptions,
    IOptions<FormatRegistryOptions> formatOptions,
    PdfOcrFallback? ocrFallback = null) : IDocumentParser
{
    public string Name => "PdfPig";
    public string Version => "1.0.0";

    public bool CanParse(FormatDefinition format) =>
        string.Equals(format.ParserName, Name, StringComparison.OrdinalIgnoreCase);

    public async Task<ParseOutcome> ParseAsync(
        Stream content,
        ParseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(request);

        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            await content.CopyToAsync(ms, cancellationToken);
            bytes = ms.ToArray();
        }

        try
        {
            using var document = PdfDocument.Open(bytes);
            var pageCount = document.NumberOfPages;
            if (pageCount > formatOptions.Value.MaxPages)
                return ParseOutcome.Failed($"Document exceeds the maximum allowed page count ({formatOptions.Value.MaxPages}).");

            var pages = new List<PageLayout>(pageCount);
            var pageLines = new List<(int PageNumber, double PageHeight, List<PdfLineInfo> Lines)>(pageCount);
            var totalWordCount = 0;

            foreach (var page in document.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();

                var words = page.GetWords()
                    .Select(w => new WordBoundingBox(
                        TextSanitizer.Sanitize(w.Text),
                        w.BoundingBox.Left,
                        w.BoundingBox.Bottom,
                        w.BoundingBox.Right,
                        w.BoundingBox.Top))
                    .Where(w => !string.IsNullOrEmpty(w.Text))
                    .ToList();

                totalWordCount += words.Count;
                pages.Add(new PageLayout(page.Number, page.Width, page.Height, page.Rotation.Value, words));
                pageLines.Add((page.Number, page.Height, GroupIntoLines(words)));
            }

            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var rawTitle = TextSanitizer.Sanitize(document.Information?.Title);

            if (totalWordCount == 0)
            {
                attributes["title"] = !string.IsNullOrEmpty(rawTitle)
                    ? rawTitle
                    : Path.GetFileNameWithoutExtension(request.FileName);

                if (ocrFallback is { IsEnabled: true })
                    return await ocrFallback.TryOcrPdfAsync(bytes, request, pageCount, attributes, pages, cancellationToken);

                return ParseOutcome.NeedsOcr(new ParsedDocument(
                    [],
                    attributes,
                    ["PDF contains no extractable text layer."],
                    pages,
                    pageCount));
            }

            var parseOpts = parsingOptions.Value;
            var repeatedHeaders = new HashSet<string>(StringComparer.Ordinal);
            var repeatedFooters = new HashSet<string>(StringComparer.Ordinal);

            if (pageCount >= parseOpts.HeaderFooterMinPages)
            {
                DetectRepeatedBands(
                    pageLines,
                    pageCount,
                    parseOpts.HeaderFooterRepeatThreshold,
                    repeatedHeaders,
                    repeatedFooters);
            }

            var blocks = new List<ParsedBlock>();
            string? firstBodyLine = null;

            foreach (var (pageNumber, pageHeight, lines) in pageLines)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var topBandY = pageHeight * 0.88;
                var bottomBandY = pageHeight * 0.12;
                var bodyLines = new List<string>();

                foreach (var line in lines)
                {
                    var norm = NormalizeForBandMatch(line.Text);
                    if (line.Bottom >= topBandY && repeatedHeaders.Contains(norm))
                    {
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Header,
                            line.Text,
                            new BlockLocator(PageNumber: pageNumber)));
                        continue;
                    }

                    if (line.Top <= bottomBandY && repeatedFooters.Contains(norm))
                    {
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Footer,
                            line.Text,
                            new BlockLocator(PageNumber: pageNumber)));
                        continue;
                    }

                    firstBodyLine ??= line.Text;
                    bodyLines.Add(line.Text);
                }

                if (bodyLines.Count > 0)
                {
                    var bodyText = TextSanitizer.Sanitize(string.Join('\n', bodyLines));
                    if (!string.IsNullOrEmpty(bodyText))
                    {
                        blocks.Add(new ParsedBlock(
                            ParsedBlockKind.Paragraph,
                            bodyText,
                            new BlockLocator(PageNumber: pageNumber)));
                    }
                }
            }

            attributes["title"] = !string.IsNullOrEmpty(rawTitle)
                ? rawTitle
                : firstBodyLine ?? Path.GetFileNameWithoutExtension(request.FileName);

            return ParseOutcome.Parsed(new ParsedDocument(
                blocks,
                attributes,
                [],
                pages,
                pageCount));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (PdfDocumentEncryptedException)
        {
            return ParseOutcome.Failed("Encrypted PDF documents are not supported.");
        }
        catch (Exception)
        {
            return ParseOutcome.Failed("Failed to parse PDF document.");
        }
    }

    private static List<PdfLineInfo> GroupIntoLines(List<WordBoundingBox> words)
    {
        if (words.Count == 0)
            return [];

        var sorted = words
            .OrderByDescending(w => w.Bottom)
            .ThenBy(w => w.Left)
            .ToList();

        var lines = new List<PdfLineInfo>();
        var current = new List<WordBoundingBox> { sorted[0] };
        var currentBottom = sorted[0].Bottom;

        for (var i = 1; i < sorted.Count; i++)
        {
            var word = sorted[i];
            if (Math.Abs(word.Bottom - currentBottom) <= 3.0)
            {
                current.Add(word);
            }
            else
            {
                lines.Add(BuildLine(current));
                current = [word];
                currentBottom = word.Bottom;
            }
        }

        lines.Add(BuildLine(current));
        return lines;
    }

    private static PdfLineInfo BuildLine(List<WordBoundingBox> words)
    {
        var ordered = words.OrderBy(w => w.Left).ToList();
        var text = TextSanitizer.Sanitize(string.Join(' ', ordered.Select(w => w.Text)));
        var bottom = ordered.Min(w => w.Bottom);
        var top = ordered.Max(w => w.Top);
        return new PdfLineInfo(text, bottom, top);
    }

    private static void DetectRepeatedBands(
        List<(int PageNumber, double PageHeight, List<PdfLineInfo> Lines)> pageLines,
        int pageCount,
        double threshold,
        HashSet<string> repeatedHeaders,
        HashSet<string> repeatedFooters)
    {
        var headerPageSets = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var footerPageSets = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);

        foreach (var (pageNumber, pageHeight, lines) in pageLines)
        {
            var topBandY = pageHeight * 0.88;
            var bottomBandY = pageHeight * 0.12;

            foreach (var line in lines)
            {
                if (string.IsNullOrEmpty(line.Text))
                    continue;

                var norm = NormalizeForBandMatch(line.Text);
                if (line.Bottom >= topBandY)
                {
                    if (!headerPageSets.TryGetValue(norm, out var set))
                    {
                        set = [];
                        headerPageSets[norm] = set;
                    }
                    set.Add(pageNumber);
                }
                else if (line.Top <= bottomBandY)
                {
                    if (!footerPageSets.TryGetValue(norm, out var set))
                    {
                        set = [];
                        footerPageSets[norm] = set;
                    }
                    set.Add(pageNumber);
                }
            }
        }

        foreach (var (norm, set) in headerPageSets)
        {
            if (set.Count >= 2 && (double)set.Count / pageCount >= threshold)
                repeatedHeaders.Add(norm);
        }

        foreach (var (norm, set) in footerPageSets)
        {
            if (set.Count >= 2 && (double)set.Count / pageCount >= threshold)
                repeatedFooters.Add(norm);
        }
    }

    private static string NormalizeForBandMatch(string text) =>
        DigitsRegex().Replace(text, "#").Trim().ToLowerInvariant();

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitsRegex();
}
