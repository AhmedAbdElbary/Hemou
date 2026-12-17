using System.Text;
using System.Text.RegularExpressions;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed partial class StructureAwareChunker(ITokenCounter tokenCounter) : IDocumentChunker
{
    public string DocumentType => "Generic";

    public IReadOnlyList<ChunkDraft> Chunk(
        ParsedDocument document,
        ChunkingBudget budget,
        string title,
        IReadOnlyDictionary<string, string>? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(budget);

        var bodyBlocks = document.Blocks
            .Where(b => b.Kind is not ParsedBlockKind.Header and not ParsedBlockKind.Footer)
            .Where(b => !string.IsNullOrWhiteSpace(b.Text))
            .ToList();

        if (bodyBlocks.Count == 0)
            return [];

        var drafts = new List<ChunkDraft>();
        var currentSection = bodyBlocks[0].SectionPath;
        var sectionBlocks = new List<ParsedBlock>();

        foreach (var block in bodyBlocks)
        {
            if (!string.Equals(block.SectionPath, currentSection, StringComparison.Ordinal))
            {
                EmitSectionChunks(sectionBlocks, currentSection, budget, title, drafts);
                sectionBlocks.Clear();
                currentSection = block.SectionPath;
            }

            sectionBlocks.Add(block);
        }

        if (sectionBlocks.Count > 0)
            EmitSectionChunks(sectionBlocks, currentSection, budget, title, drafts);

        return drafts;
    }

    private void EmitSectionChunks(
        List<ParsedBlock> blocks,
        string? sectionPath,
        ChunkingBudget budget,
        string title,
        List<ChunkDraft> drafts)
    {
        var units = new List<(string Text, BlockLocator Locator)>();
        foreach (var block in blocks)
        {
            if (tokenCounter.CountTokens(block.Text) <= budget.MaxTokens)
            {
                units.Add((block.Text, block.Locator));
                continue;
            }

            foreach (var part in SplitOversizedText(block.Text, budget.MaxTokens))
                units.Add((part, block.Locator));
        }

        var currentParts = new List<string>();
        BlockLocator? firstLocator = null;
        BlockLocator? lastLocator = null;
        string? previousChunkText = null;

        foreach (var (text, locator) in units)
        {
            var candidate = currentParts.Count == 0
                ? PrependOverlapIfNeeded(text, previousChunkText, budget)
                : $"{string.Join("\n\n", currentParts)}\n\n{text}";

            var candidateTokens = tokenCounter.CountTokens(candidate);

            if (currentParts.Count > 0 && candidateTokens > budget.MaxTokens)
            {
                previousChunkText = FlushChunk(currentParts, firstLocator!, lastLocator!, sectionPath, title, drafts);
                currentParts.Clear();

                var withOverlap = PrependOverlapIfNeeded(text, previousChunkText, budget);
                currentParts.Add(withOverlap);
                firstLocator = locator;
                lastLocator = locator;
                continue;
            }

            if (currentParts.Count == 0)
            {
                currentParts.Add(candidate);
                firstLocator = locator;
                lastLocator = locator;
            }
            else
            {
                currentParts.Add(text);
                lastLocator = locator;
            }

            if (tokenCounter.CountTokens(string.Join("\n\n", currentParts)) >= budget.TargetTokens)
            {
                previousChunkText = FlushChunk(currentParts, firstLocator!, lastLocator!, sectionPath, title, drafts);
                currentParts.Clear();
                firstLocator = null;
                lastLocator = null;
            }
        }

        if (currentParts.Count > 0)
            FlushChunk(currentParts, firstLocator!, lastLocator!, sectionPath, title, drafts);
    }

    private string PrependOverlapIfNeeded(string nextText, string? previousChunkText, ChunkingBudget budget)
    {
        if (string.IsNullOrEmpty(previousChunkText) || budget.OverlapTokens <= 0)
            return nextText;

        var overlap = ExtractTrailingOverlap(previousChunkText, budget.OverlapTokens);
        if (string.IsNullOrEmpty(overlap))
            return nextText;

        var combined = $"{overlap}\n\n{nextText}";
        return tokenCounter.CountTokens(combined) <= budget.MaxTokens ? combined : nextText;
    }

    private string ExtractTrailingOverlap(string text, int maxOverlapTokens)
    {
        var words = WhitespaceRegex().Split(text.Trim());
        if (words.Length == 0)
            return string.Empty;

        var selected = new List<string>();
        for (var i = words.Length - 1; i >= 0; i--)
        {
            selected.Insert(0, words[i]);
            var candidate = string.Join(' ', selected);
            if (tokenCounter.CountTokens(candidate) > maxOverlapTokens)
            {
                selected.RemoveAt(0);
                break;
            }
        }

        return string.Join(' ', selected);
    }

    private string FlushChunk(
        List<string> parts,
        BlockLocator firstLocator,
        BlockLocator lastLocator,
        string? sectionPath,
        string title,
        List<ChunkDraft> drafts)
    {
        var content = string.Join("\n\n", parts);
        var tokenCount = tokenCounter.CountTokens(content);
        var embeddingText = BuildEmbeddingText(title, sectionPath, content);

        drafts.Add(new ChunkDraft(
            Ordinal: drafts.Count,
            Content: content,
            EmbeddingText: embeddingText,
            TokenCount: tokenCount,
            PageNumber: firstLocator.PageNumber,
            StartLine: firstLocator.StartLine,
            EndLine: lastLocator.EndLine ?? lastLocator.StartLine,
            SectionPath: sectionPath,
            CharOffset: firstLocator.CharOffset,
            Length: content.Length));

        return content;
    }

    private IEnumerable<string> SplitOversizedText(string text, int maxTokens)
    {
        var sentences = SentenceSplitRegex().Split(text)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToList();

        var current = new StringBuilder();
        foreach (var sentence in sentences)
        {
            if (tokenCounter.CountTokens(sentence) > maxTokens)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString().Trim();
                    current.Clear();
                }

                foreach (var wordChunk in SplitByWords(sentence, maxTokens))
                    yield return wordChunk;
                continue;
            }

            var candidate = current.Length == 0 ? sentence : $"{current} {sentence}";
            if (tokenCounter.CountTokens(candidate) > maxTokens)
            {
                yield return current.ToString().Trim();
                current.Clear();
                current.Append(sentence);
            }
            else
            {
                if (current.Length > 0)
                    current.Append(' ');
                current.Append(sentence);
            }
        }

        if (current.Length > 0)
            yield return current.ToString().Trim();
    }

    private IEnumerable<string> SplitByWords(string text, int maxTokens)
    {
        var words = WhitespaceRegex().Split(text.Trim())
            .Where(w => !string.IsNullOrEmpty(w));

        var current = new StringBuilder();
        foreach (var word in words)
        {
            if (tokenCounter.CountTokens(word) > maxTokens)
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }

                foreach (var segment in SplitOversizedWord(word, maxTokens))
                    yield return segment;
                continue;
            }

            var candidate = current.Length == 0 ? word : $"{current} {word}";
            if (current.Length > 0 && tokenCounter.CountTokens(candidate) > maxTokens)
            {
                yield return current.ToString();
                current.Clear();
                current.Append(word);
            }
            else
            {
                if (current.Length > 0)
                    current.Append(' ');
                current.Append(word);
            }
        }

        if (current.Length > 0)
            yield return current.ToString();
    }

    private IEnumerable<string> SplitOversizedWord(string word, int maxTokens)
    {
        var start = 0;
        while (start < word.Length)
        {
            var low = 1;
            var high = word.Length - start;
            var best = 1;

            while (low <= high)
            {
                var mid = low + ((high - low) / 2);
                var slice = word.Substring(start, mid);
                if (tokenCounter.CountTokens(slice) <= maxTokens)
                {
                    best = mid;
                    low = mid + 1;
                }
                else
                {
                    high = mid - 1;
                }
            }

            yield return word.Substring(start, best);
            start += best;
        }
    }

    private static string BuildEmbeddingText(string title, string? sectionPath, string content) =>
        string.IsNullOrWhiteSpace(sectionPath)
            ? $"{title}\n\n{content}"
            : $"{title}\n{sectionPath}\n\n{content}";

    [GeneratedRegex(@"(?<=[.!?])\s+|\n+")]
    private static partial Regex SentenceSplitRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}
