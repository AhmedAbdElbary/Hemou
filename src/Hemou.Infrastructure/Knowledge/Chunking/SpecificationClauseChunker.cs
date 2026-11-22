using System.Text;
using System.Text.RegularExpressions;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed partial class SpecificationClauseChunker(ITokenCounter tokenCounter) : IDocumentChunker
{
    public string DocumentType => "TechnicalSpecification";

    public IReadOnlyList<ChunkDraft> Chunk(
        ParsedDocument document,
        ChunkingBudget budget,
        string title,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(budget);

        var meta = metadata ?? document.Attributes;
        var specNo = meta.GetValueOrDefault("spec_number") ?? title;
        var rev = meta.GetValueOrDefault("revision") ?? string.Empty;
        var headerPrefix = string.IsNullOrWhiteSpace(rev)
            ? $"Specification {specNo} · {title}"
            : $"Specification {specNo} Rev {rev} · {title}";

        var bodyBlocks = document.Blocks
            .Where(b => b.Kind is not ParsedBlockKind.Header and not ParsedBlockKind.Footer)
            .Where(b => !string.IsNullOrWhiteSpace(b.Text))
            .ToList();

        var drafts = new List<ChunkDraft>();
        var ordinal = 0;

        string? currentClause = null;
        int currentPage = 1;
        var clauseLines = new List<string>();

        foreach (var block in bodyBlocks)
        {
            var page = block.Locator.PageNumber ?? 1;
            var lines = block.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                var match = ClauseHeadingRegex().Match(line);
                if (match.Success)
                {
                    FlushClause(drafts, ref ordinal, headerPrefix, currentClause, currentPage, clauseLines);
                    currentClause = match.Groups[1].Value;
                    currentPage = page;
                    clauseLines.Add(line);
                }
                else
                {
                    if (currentClause is null)
                        currentPage = page;
                    clauseLines.Add(line);
                }
            }
        }

        FlushClause(drafts, ref ordinal, headerPrefix, currentClause, currentPage, clauseLines);
        return drafts;
    }

    private void FlushClause(
        List<ChunkDraft> drafts,
        ref int ordinal,
        string headerPrefix,
        string? clauseNumber,
        int pageNumber,
        List<string> lines)
    {
        if (lines.Count == 0)
            return;

        var content = string.Join('\n', lines);
        lines.Clear();

        var sectionPath = string.IsNullOrWhiteSpace(clauseNumber) ? "preamble" : $"clause:{clauseNumber}";
        var embeddingText = $"{headerPrefix} · {sectionPath}\n{content}";

        drafts.Add(new ChunkDraft(
            ordinal++,
            content,
            embeddingText,
            tokenCounter.CountTokens(content),
            PageNumber: pageNumber,
            SectionPath: sectionPath));
    }

    [GeneratedRegex(@"^(\d+(?:\.\d+){1,3})\s+(.+)$")]
    private static partial Regex ClauseHeadingRegex();
}
