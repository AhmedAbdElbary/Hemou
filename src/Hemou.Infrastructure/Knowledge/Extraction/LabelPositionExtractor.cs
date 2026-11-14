using Hemou.Domain.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed class LabelPositionExtractor(ExtractionOptions options)
{
    public IReadOnlyList<ExtractedFieldInput> Extract(
        ParsedDocument document,
        DocumentTypeDefinition typeDef,
        IReadOnlySet<string> alreadyExtracted)
    {
        var firstPage = document.Pages.FirstOrDefault();
        if (firstPage is null || firstPage.Width <= 0 || firstPage.Height <= 0)
            return [];

        var results = new List<ExtractedFieldInput>();
        var lines = GroupWordsByLine(firstPage.Words);

        foreach (var field in typeDef.FieldSchemas)
        {
            if (alreadyExtracted.Contains(field.Name))
                continue;

            if (!options.LabelSynonyms.TryGetValue(field.Name, out var synonyms) || synonyms.Length == 0)
                continue;

            foreach (var line in lines)
            {
                var lineText = string.Join(' ', line.Select(w => w.Text));
                var matchedSyn = synonyms.FirstOrDefault(s =>
                    lineText.Contains(s, StringComparison.OrdinalIgnoreCase));

                if (matchedSyn is null)
                    continue;

                var idx = lineText.IndexOf(matchedSyn, StringComparison.OrdinalIgnoreCase);
                var value = lineText[(idx + matchedSyn.Length)..].Trim();
                if (string.IsNullOrWhiteSpace(value))
                    continue;

                var left = line.Min(w => w.Left) / firstPage.Width;
                var bottom = line.Min(w => w.Bottom) / firstPage.Height;
                var right = line.Max(w => w.Right) / firstPage.Width;
                var top = line.Max(w => w.Top) / firstPage.Height;

                results.Add(new ExtractedFieldInput(
                    field.Name,
                    value,
                    null,
                    0.85,
                    ExtractionMethod.LabelPosition,
                    firstPage.PageNumber,
                    BoundingBox.Create(left, bottom, right, top, firstPage.Width, firstPage.Height),
                    field.IsPersonalData));
                break;
            }
        }

        return results;
    }

    private static List<List<WordBoundingBox>> GroupWordsByLine(IReadOnlyList<WordBoundingBox> words)
    {
        var lines = new List<List<WordBoundingBox>>();
        foreach (var word in words.OrderByDescending(w => w.Bottom).ThenBy(w => w.Left))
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
