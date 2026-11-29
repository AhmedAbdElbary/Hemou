using Hemou.Application.SoftwareKnowledge.Contracts;
using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

public static class CodeChunker
{
    private const double CharsPerToken = 3.5;

    public static IReadOnlyList<CodeUnitChunkPayloadV1> Chunk(
        string repositoryName,
        string relativePath,
        string content,
        IReadOnlyList<SymbolDescriptor> symbols,
        int targetTokens = 300,
        int maxTokens = 512,
        int overlapTokens = 40)
    {
        if (string.IsNullOrWhiteSpace(content))
            return [];

        var normalized = content.Replace("\r\n", "\n", StringComparison.Ordinal);
        var lines = normalized.Split('\n');
        if (lines.Length == 0)
            return [];

        var chunkTargets = SelectTargetSymbols(symbols);
        var results = new List<CodeUnitChunkPayloadV1>();
        var ordinal = 0;

        if (chunkTargets.Count == 0)
        {
            var header = $"{repositoryName} · {relativePath}";
            foreach (var (startLine, endLine, text, tokens) in SplitLineWindow(
                lines,
                1,
                lines.Length,
                header,
                targetTokens,
                maxTokens,
                overlapTokens))
            {
                results.Add(new CodeUnitChunkPayloadV1(
                    ordinal++,
                    text,
                    tokens,
                    startLine,
                    endLine,
                    SymbolName: null));
            }

            return results;
        }

        foreach (var symbol in chunkTargets)
        {
            var start = Math.Clamp(symbol.LineRange.StartLine, 1, lines.Length);
            var end = Math.Clamp(symbol.LineRange.EndLine, start, lines.Length);
            var header = $"{repositoryName} · {relativePath} · {symbol.Signature}";

            foreach (var (winStart, winEnd, text, tokens) in SplitLineWindow(
                lines,
                start,
                end,
                header,
                targetTokens,
                maxTokens,
                overlapTokens))
            {
                results.Add(new CodeUnitChunkPayloadV1(
                    ordinal++,
                    text,
                    tokens,
                    winStart,
                    winEnd,
                    symbol.FullyQualifiedName));
            }
        }

        return results;
    }

    private static List<SymbolDescriptor> SelectTargetSymbols(IReadOnlyList<SymbolDescriptor> symbols)
    {
        if (symbols.Count == 0)
            return [];

        var memberSymbols = symbols
            .Where(s => s.Kind is SymbolKind.Method or SymbolKind.Function or SymbolKind.Constructor or SymbolKind.Property)
            .ToList();

        var standaloneTypes = symbols
            .Where(s => s.Kind is SymbolKind.Class or SymbolKind.Interface or SymbolKind.Struct or SymbolKind.Record or SymbolKind.Enum or SymbolKind.TypeAlias)
            .Where(t => !memberSymbols.Any(m =>
                m.LineRange.StartLine >= t.LineRange.StartLine &&
                m.LineRange.EndLine <= t.LineRange.EndLine))
            .ToList();

        var combined = memberSymbols
            .Concat(standaloneTypes)
            .OrderBy(s => s.LineRange.StartLine)
            .ThenBy(s => s.LineRange.EndLine)
            .ToList();

        return combined;
    }

    private static IEnumerable<(int StartLine, int EndLine, string Text, int TokenCount)> SplitLineWindow(
        string[] allLines,
        int startLine,
        int endLine,
        string header,
        int targetTokens,
        int maxTokens,
        int overlapTokens)
    {
        var maxChars = Math.Max(200, (int)(maxTokens * CharsPerToken));
        var targetChars = Math.Max(120, Math.Min(maxChars, (int)(targetTokens * CharsPerToken)));
        var overlapChars = Math.Max(0, (int)(overlapTokens * CharsPerToken));

        var fullBody = string.Join('\n', allLines.Skip(startLine - 1).Take(endLine - startLine + 1));
        var fullText = $"{header}\n{fullBody}";
        var fullTokens = EstimateTokens(fullText);

        if (fullTokens <= maxTokens)
        {
            yield return (startLine, endLine, fullText, fullTokens);
            yield break;
        }

        var cursor = startLine;
        while (cursor <= endLine)
        {
            var winEnd = cursor;
            var charCount = header.Length + 1;

            while (winEnd <= endLine)
            {
                var lineLen = allLines[winEnd - 1].Length + 1;
                if (winEnd > cursor && (charCount + lineLen > targetChars || charCount + lineLen > maxChars))
                {
                    winEnd--;
                    break;
                }

                charCount += lineLen;
                if (winEnd == endLine)
                    break;

                winEnd++;
            }

            if (winEnd < cursor)
                winEnd = cursor;

            var body = string.Join('\n', allLines.Skip(cursor - 1).Take(winEnd - cursor + 1));
            foreach (var piece in EmitWithinBudget(cursor, header, body, maxTokens))
                yield return piece;

            if (winEnd >= endLine)
                break;

            var nextCursor = winEnd + 1;
            if (overlapChars > 0)
            {
                var backChars = 0;
                var backLine = winEnd;
                while (backLine > cursor && backChars < overlapChars)
                {
                    backChars += allLines[backLine - 1].Length + 1;
                    backLine--;
                }

                if (backLine + 1 > cursor && backLine + 1 <= winEnd)
                    nextCursor = backLine + 1;
            }

            cursor = nextCursor;
        }
    }

    private static int EstimateTokens(string text) =>
        Math.Max(1, (int)Math.Ceiling(text.Length / CharsPerToken));

    // Splits a window whose text exceeds maxTokens (e.g. one very long line) into character segments
    // so every emitted chunk stays within the token budget.
    private static IEnumerable<(int StartLine, int EndLine, string Text, int TokenCount)> EmitWithinBudget(
        int startLine,
        string header,
        string body,
        int maxTokens)
    {
        var text = $"{header}\n{body}";
        var tokens = EstimateTokens(text);
        if (tokens <= maxTokens)
        {
            yield return (startLine, startLine + CountNewlines(body, 0, body.Length), text, tokens);
            yield break;
        }

        var budgetChars = Math.Max(2, (int)Math.Floor(maxTokens * CharsPerToken));
        var boundedHeader = header.Length > budgetChars / 2 ? header[..(budgetChars / 2)] : header;
        var segmentChars = Math.Max(1, budgetChars - boundedHeader.Length - 1);

        var offset = 0;
        while (offset < body.Length)
        {
            var length = Math.Min(segmentChars, body.Length - offset);
            if (length > 1 && offset + length < body.Length && char.IsHighSurrogate(body[offset + length - 1]))
                length--;

            var segment = body.Substring(offset, length);
            var segmentStart = startLine + CountNewlines(body, 0, offset);
            var segmentEnd = segmentStart + CountNewlines(body, offset, segment.EndsWith('\n') ? length - 1 : length);
            var segmentText = $"{boundedHeader}\n{segment}";
            yield return (segmentStart, segmentEnd, segmentText, EstimateTokens(segmentText));
            offset += length;
        }
    }

    private static int CountNewlines(string value, int start, int length)
    {
        var count = 0;
        for (var i = start; i < start + length; i++)
        {
            if (value[i] == '\n')
                count++;
        }

        return count;
    }
}
