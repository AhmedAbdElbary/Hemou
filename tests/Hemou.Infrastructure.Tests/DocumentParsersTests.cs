using System.Text;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;
using Hemou.Infrastructure.Knowledge.Formats;
using Hemou.Infrastructure.Knowledge.Parsing;
using Microsoft.Extensions.Options;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;

namespace Hemou.Infrastructure.Tests;

public sealed class DocumentParsersTests
{
    private static readonly FormatDefinition PdfFormat = new("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig");
    private static readonly FormatDefinition MdFormat = new("markdown", [".md"], ["text/markdown"], true, null, "Markdig");
    private static readonly FormatDefinition TxtFormat = new("text", [".txt"], ["text/plain"], true, null, "PlainText");

    [Fact]
    public async Task PdfParser_FourPagePdfWithRepeatedHeaderAndFooter_SeparatesHeaderFooterFromBody()
    {
        var pdfBytes = BuildPdf(pageCount: 4, includeHeaderFooter: true, includeBody: true);
        var parser = CreatePdfParser();

        await using var stream = new MemoryStream(pdfBytes);
        var outcome = await parser.ParseAsync(stream, new ParseRequest("spec.pdf", PdfFormat));

        Assert.Equal(ParseStatus.Parsed, outcome.Status);
        var doc = Assert.IsType<ParsedDocument>(outcome.Document);
        Assert.Equal(4, doc.PageCount);

        var headers = doc.Blocks.Where(b => b.Kind == ParsedBlockKind.Header).ToList();
        var footers = doc.Blocks.Where(b => b.Kind == ParsedBlockKind.Footer).ToList();
        var body = doc.Blocks.Where(b => b.Kind == ParsedBlockKind.Paragraph).ToList();

        Assert.Equal(4, headers.Count);
        Assert.All(headers, h => Assert.Contains("ACME Confidential", h.Text));

        Assert.Equal(4, footers.Count);
        Assert.All(footers, f => Assert.StartsWith("Page ", f.Text));

        Assert.Equal(4, body.Count);
        Assert.All(body, b =>
        {
            Assert.Contains("Body content for page", b.Text);
            Assert.DoesNotContain("ACME Confidential", b.Text);
            Assert.DoesNotContain("Page ", b.Text);
        });
    }

    [Fact]
    public async Task PdfParser_TwoPagePdfWithSameHeader_TreatsAllLinesAsBody()
    {
        var pdfBytes = BuildPdf(pageCount: 2, includeHeaderFooter: true, includeBody: true);
        var parser = CreatePdfParser();

        await using var stream = new MemoryStream(pdfBytes);
        var outcome = await parser.ParseAsync(stream, new ParseRequest("short.pdf", PdfFormat));

        Assert.Equal(ParseStatus.Parsed, outcome.Status);
        var doc = Assert.IsType<ParsedDocument>(outcome.Document);

        Assert.DoesNotContain(doc.Blocks, b => b.Kind is ParsedBlockKind.Header or ParsedBlockKind.Footer);
        Assert.Equal(2, doc.Blocks.Count(b => b.Kind == ParsedBlockKind.Paragraph));
    }

    [Fact]
    public async Task PdfParser_NoTextLayer_ReturnsNeedsOcrWithZeroBlocks()
    {
        var pdfBytes = BuildPdf(pageCount: 2, includeHeaderFooter: false, includeBody: false);
        var parser = CreatePdfParser();

        await using var stream = new MemoryStream(pdfBytes);
        var outcome = await parser.ParseAsync(stream, new ParseRequest("scanned.pdf", PdfFormat));

        Assert.Equal(ParseStatus.NeedsOcr, outcome.Status);
        Assert.NotNull(outcome.Document);
        Assert.Empty(outcome.Document.Blocks);
        Assert.Equal(2, outcome.Document.PageCount);
    }

    [Fact]
    public async Task PdfParser_CorruptBytesWithPdfHeader_ReturnsFailedWithSafeMessage()
    {
        var corrupt = "%PDF-1.7\nnot-a-valid-pdf-xref-or-trailer"u8.ToArray();
        var parser = CreatePdfParser();

        await using var stream = new MemoryStream(corrupt);
        var outcome = await parser.ParseAsync(stream, new ParseRequest("corrupt.pdf", PdfFormat));

        Assert.Equal(ParseStatus.Failed, outcome.Status);
        Assert.Null(outcome.Document);
        Assert.Equal("Failed to parse PDF document.", outcome.ErrorMessage);
    }

    [Fact]
    public async Task PdfParser_PopulatesPageLayoutAndWordBoundingBoxes()
    {
        var pdfBytes = BuildPdf(pageCount: 1, includeHeaderFooter: false, includeBody: true);
        var parser = CreatePdfParser();

        await using var stream = new MemoryStream(pdfBytes);
        var outcome = await parser.ParseAsync(stream, new ParseRequest("layout.pdf", PdfFormat));

        Assert.Equal(ParseStatus.Parsed, outcome.Status);
        var doc = outcome.Document!;
        var page = Assert.Single(doc.Pages);
        Assert.Equal(1, page.PageNumber);
        Assert.True(page.Width > 0);
        Assert.True(page.Height > 0);
        Assert.NotEmpty(page.Words);
        Assert.All(page.Words, w => Assert.True(w.Right >= w.Left && w.Top >= w.Bottom));
    }

    [Fact]
    public async Task MarkdigParser_NestedHeadingsAndPipeTable_BuildsSectionPathsAndTitle()
    {
        const string markdown = """
            # Piping Spec
            Intro paragraph.

            ## Welding
            ### Inspection
            Inspect 100% of welds.

            - Item A
            - Item B

            | Grade | Temp |
            | --- | --- |
            | A106 | 400C |
            """;

        var parser = new MarkdigDocumentParser();
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(markdown));

        var outcome = await parser.ParseAsync(stream, new ParseRequest("spec.md", MdFormat));

        Assert.Equal(ParseStatus.Parsed, outcome.Status);
        var doc = outcome.Document!;
        Assert.Equal("Piping Spec", doc.Attributes["title"]);

        var inspectionParagraph = doc.Blocks.First(b =>
            b.Kind == ParsedBlockKind.Paragraph && b.Text.Contains("Inspect 100%"));
        Assert.Equal("Piping Spec > Welding > Inspection", inspectionParagraph.SectionPath);
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.List);
        Assert.Contains(doc.Blocks, b => b.Kind == ParsedBlockKind.Table);
    }

    [Fact]
    public async Task PlainTextParser_SanitizesControlCharsAndSplitsParagraphs()
    {
        const string raw = "\uFEFFFirst\0\u200B paragraph\r\nline two\r\n\r\nSecond\u0007 paragraph";
        var parser = new PlainTextDocumentParser();
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(raw));

        var outcome = await parser.ParseAsync(stream, new ParseRequest("notes.txt", TxtFormat));

        Assert.Equal(ParseStatus.Parsed, outcome.Status);
        var doc = outcome.Document!;
        Assert.Equal(2, doc.Blocks.Count);
        Assert.Equal("First paragraph\nline two", doc.Blocks[0].Text);
        Assert.Equal("Second paragraph", doc.Blocks[1].Text);
        Assert.Equal(1, doc.Blocks[0].Locator.StartLine);
    }

    [Fact]
    public async Task GuardedDocumentParser_SlowParser_TimesOutAndReturnsFailed()
    {
        var formatOpts = Options.Create(new FormatRegistryOptions
        {
            DefaultMaxBytes = 1024 * 1024,
            ParseTimeoutSeconds = 1,
            MaxPages = 100,
            SniffHeadBytes = 512
        });

        var guarded = new GuardedDocumentParser(new SlowFakeParser(), formatOpts);
        await using var stream = new MemoryStream("hello"u8.ToArray());

        var outcome = await guarded.ParseAsync(stream, new ParseRequest("slow.txt", TxtFormat));

        Assert.Equal(ParseStatus.Failed, outcome.Status);
        Assert.Equal("Parsing timed out.", outcome.ErrorMessage);
    }

    [Fact]
    public async Task GuardedDocumentParser_ExceedingMaxPages_ReturnsFailed()
    {
        var pdfBytes = BuildPdf(pageCount: 4, includeHeaderFooter: false, includeBody: true);
        var formatOpts = Options.Create(new FormatRegistryOptions
        {
            DefaultMaxBytes = 1024 * 1024,
            ParseTimeoutSeconds = 30,
            MaxPages = 2,
            SniffHeadBytes = 512
        });

        var inner = new PdfPigDocumentParser(Options.Create(new ParsingOptions()), formatOpts);
        var guarded = new GuardedDocumentParser(inner, formatOpts);

        await using var stream = new MemoryStream(pdfBytes);
        var outcome = await guarded.ParseAsync(stream, new ParseRequest("four-pages.pdf", PdfFormat));

        Assert.Equal(ParseStatus.Failed, outcome.Status);
        Assert.Contains("maximum allowed page count", outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    private static PdfPigDocumentParser CreatePdfParser() =>
        new(
            Options.Create(new ParsingOptions { HeaderFooterMinPages = 3, HeaderFooterRepeatThreshold = 0.6 }),
            Options.Create(new FormatRegistryOptions { DefaultMaxBytes = 10 * 1024 * 1024, ParseTimeoutSeconds = 30, MaxPages = 500, SniffHeadBytes = 512 }));

    private static byte[] BuildPdf(int pageCount, bool includeHeaderFooter, bool includeBody)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);

        for (var i = 1; i <= pageCount; i++)
        {
            var page = builder.AddPage(PageSize.A4);
            var height = page.PageSize.Top;

            if (includeHeaderFooter)
            {
                page.AddText("ACME Confidential", 12, new PdfPoint(50, height - 30), font);
                page.AddText($"Page {i}", 12, new PdfPoint(50, 30), font);
            }

            if (includeBody)
            {
                page.AddText($"Body content for page {i}", 12, new PdfPoint(50, height / 2), font);
            }
        }

        return builder.Build();
    }

    private sealed class SlowFakeParser : IDocumentParser
    {
        public string Name => "Slow";
        public string Version => "1.0.0";
        public bool CanParse(FormatDefinition format) => true;

        public async Task<ParseOutcome> ParseAsync(Stream content, ParseRequest request, CancellationToken cancellationToken = default)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            return ParseOutcome.NeedsOcr();
        }
    }
}
