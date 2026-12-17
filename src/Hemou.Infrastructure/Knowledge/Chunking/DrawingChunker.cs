using System.Text;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed class DrawingChunker(ITokenCounter tokenCounter) : IDocumentChunker
{
    public string DocumentType => "Drawing";

    public IReadOnlyList<ChunkDraft> Chunk(
        ParsedDocument document,
        ChunkingBudget budget,
        string title,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(budget);

        var meta = metadata ?? document.Attributes;
        var dwgNo = meta.GetValueOrDefault("drawing_number") ?? title;
        var rev = meta.GetValueOrDefault("revision") ?? string.Empty;
        var dwgTitle = meta.GetValueOrDefault("drawing_title") ?? title;
        var tag = meta.GetValueOrDefault("equipment_tag");
        var headerPrefix = BuildHeaderPrefix(dwgNo, rev, dwgTitle, tag);

        var firstPage = document.Pages.FirstOrDefault();
        var pageWidth = firstPage?.Width is > 0 ? firstPage.Width : 1190.0;
        var pageHeight = firstPage?.Height is > 0 ? firstPage.Height : 842.0;

        var drafts = new List<ChunkDraft>();
        var ordinal = 0;

        // 1. Drawing-card chunk (title block metadata)
        var cardSb = new StringBuilder();
        cardSb.AppendLine(headerPrefix);
        foreach (var kv in meta.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            cardSb.AppendLine($"{kv.Key}: {kv.Value}");
        var cardContent = cardSb.ToString().Trim();
        drafts.Add(new ChunkDraft(
            ordinal++,
            cardContent,
            $"{headerPrefix}\n{cardContent}",
            tokenCounter.CountTokens(cardContent),
            PageNumber: 1,
            SectionPath: "title-block",
            BboxLeft: 0.50,
            BboxBottom: 0.03,
            BboxRight: 0.97,
            BboxTop: 0.28));

        // 2. Notes, BOM, Revision-table chunks with exact line-derived bounding boxes
        var lines = GroupLines(firstPage);
        EmitSectionChunk(drafts, ref ordinal, headerPrefix, "notes", "NOTES:", ["BILL OF MATERIALS", "REVISION TABLE", "DWG NO:", "TEMPLATE:"], lines, pageWidth, pageHeight);
        EmitSectionChunk(drafts, ref ordinal, headerPrefix, "bom", "BILL OF MATERIALS", ["NOTES:", "REVISION TABLE", "DWG NO:", "TEMPLATE:"], lines, pageWidth, pageHeight);
        EmitSectionChunk(drafts, ref ordinal, headerPrefix, "revision-table", "REVISION TABLE", ["NOTES:", "BILL OF MATERIALS", "DWG NO:", "TEMPLATE:"], lines, pageWidth, pageHeight);

        return drafts;
    }

    private void EmitSectionChunk(
        List<ChunkDraft> drafts,
        ref int ordinal,
        string headerPrefix,
        string sectionPath,
        string startMarker,
        string[] stopMarkers,
        List<List<WordBoundingBox>> lines,
        double pageWidth,
        double pageHeight)
    {
        var startIdx = lines.FindIndex(l =>
            string.Join(' ', l.Select(w => w.Text)).Contains(startMarker, StringComparison.OrdinalIgnoreCase));
        if (startIdx < 0)
            return;

        var capturedLines = new List<List<WordBoundingBox>> { lines[startIdx] };
        for (var i = startIdx + 1; i < lines.Count; i++)
        {
            var lineText = string.Join(' ', lines[i].Select(w => w.Text));
            if (stopMarkers.Any(m => lineText.Contains(m, StringComparison.OrdinalIgnoreCase)))
                break;

            // Stop if vertical gap is large (title block boundary)
            var prevBottom = lines[i - 1].Min(w => w.Bottom);
            var currTop = lines[i].Max(w => w.Top);
            if (prevBottom - currTop > 40.0)
                break;

            capturedLines.Add(lines[i]);
        }

        var words = capturedLines.SelectMany(l => l).ToList();
        var content = string.Join('\n', capturedLines.Select(l => string.Join(' ', l.Select(w => w.Text))));
        if (string.IsNullOrWhiteSpace(content))
            return;

        var embeddingText = $"{headerPrefix}\n[{sectionPath}]\n{content}";
        drafts.Add(new ChunkDraft(
            ordinal++,
            content,
            embeddingText,
            tokenCounter.CountTokens(content),
            PageNumber: 1,
            SectionPath: sectionPath,
            BboxLeft: Math.Clamp(words.Min(w => w.Left) / pageWidth, 0.0, 1.0),
            BboxBottom: Math.Clamp(words.Min(w => w.Bottom) / pageHeight, 0.0, 1.0),
            BboxRight: Math.Clamp(words.Max(w => w.Right) / pageWidth, 0.0, 1.0),
            BboxTop: Math.Clamp(words.Max(w => w.Top) / pageHeight, 0.0, 1.0)));
    }

    private static string BuildHeaderPrefix(string dwgNo, string rev, string title, string? tag)
    {
        var revPart = string.IsNullOrWhiteSpace(rev) ? string.Empty : $" Rev {rev}";
        var tagPart = string.IsNullOrWhiteSpace(tag) ? string.Empty : $" · Tag {tag}";
        return $"Drawing {dwgNo}{revPart} · {title}{tagPart}";
    }

    private static List<List<WordBoundingBox>> GroupLines(PageLayout? page)
    {
        if (page is null || page.Words.Count == 0)
            return [];

        var lines = new List<List<WordBoundingBox>>();
        foreach (var word in page.Words.OrderByDescending(w => w.Bottom).ThenBy(w => w.Left))
        {
            var existing = lines.FirstOrDefault(l => Math.Abs(l[0].Bottom - word.Bottom) <= 4.0);
            if (existing is not null)
                existing.Add(word);
            else
                lines.Add([word]);
        }

        foreach (var line in lines)
            line.Sort((a, b) => a.Left.CompareTo(b.Left));

        return lines;
    }
}
