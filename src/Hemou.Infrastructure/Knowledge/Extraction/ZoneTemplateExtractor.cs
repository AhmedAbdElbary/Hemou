using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed class ZoneTemplateExtractor(
    IDocumentTypeRegistry registry,
    ExtractionOptions options)
{
    public IReadOnlyList<ExtractedFieldInput> Extract(
        ParsedDocument document,
        DocumentTypeDefinition typeDef)
    {
        var firstPage = document.Pages.FirstOrDefault();
        if (firstPage is null || firstPage.Width <= 0 || firstPage.Height <= 0)
            return [];

        var templates = registry.GetTemplatesForType(typeDef.Name);
        if (templates.Count == 0)
            return [];

        var pageText = string.Join(' ', firstPage.Words.Select(w => w.Text));
        var matchedTemplate = templates.FirstOrDefault(t =>
            t.SignatureRules.Count > 0 &&
            t.SignatureRules.All(rule => pageText.Contains(rule, StringComparison.OrdinalIgnoreCase)));

        if (matchedTemplate is null)
            return [];

        var piiByField = typeDef.FieldSchemas.ToDictionary(
            f => f.Name,
            f => f.IsPersonalData,
            StringComparer.OrdinalIgnoreCase);

        var results = new List<ExtractedFieldInput>();

        foreach (var zone in matchedTemplate.Zones)
        {
            var zoneWords = firstPage.Words
                .Where(w =>
                {
                    var cx = ((w.Left + w.Right) / 2.0) / firstPage.Width;
                    var cy = ((w.Bottom + w.Top) / 2.0) / firstPage.Height;
                    return cx >= zone.NormalizedLeft && cx <= zone.NormalizedRight &&
                           cy >= zone.NormalizedBottom && cy <= zone.NormalizedTop;
                })
                .OrderByDescending(w => Math.Round(w.Bottom / 4.0))
                .ThenBy(w => w.Left)
                .ToList();

            if (zoneWords.Count == 0)
                continue;

            var valueWords = StripLeadingLabelWords(zoneWords, zone.FieldName);
            if (valueWords.Count == 0)
                continue;

            var value = string.Join(' ', valueWords.Select(w => w.Text)).Trim();
            if (string.IsNullOrWhiteSpace(value))
                continue;

            var left = valueWords.Min(w => w.Left) / firstPage.Width;
            var bottom = valueWords.Min(w => w.Bottom) / firstPage.Height;
            var right = valueWords.Max(w => w.Right) / firstPage.Width;
            var top = valueWords.Max(w => w.Top) / firstPage.Height;

            results.Add(new ExtractedFieldInput(
                zone.FieldName,
                value,
                null,
                0.96,
                ExtractionMethod.ZoneTemplate,
                firstPage.PageNumber,
                BoundingBox.Create(left, bottom, right, top, firstPage.Width, firstPage.Height),
                piiByField.GetValueOrDefault(zone.FieldName, false)));
        }

        return results;
    }

    private List<WordBoundingBox> StripLeadingLabelWords(List<WordBoundingBox> zoneWords, string fieldName)
    {
        var joined = string.Join(' ', zoneWords.Select(w => w.Text));
        if (options.LabelSynonyms.TryGetValue(fieldName, out var synonyms))
        {
            foreach (var syn in synonyms)
            {
                if (joined.StartsWith(syn, StringComparison.OrdinalIgnoreCase))
                {
                    var synWordCount = syn.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                    if (zoneWords.Count > synWordCount)
                        return zoneWords.Skip(synWordCount).ToList();
                }
            }
        }

        var colonIdx = zoneWords.FindIndex(w => w.Text.EndsWith(':'));
        if (colonIdx >= 0 && colonIdx + 1 < zoneWords.Count && colonIdx <= 2)
            return zoneWords.Skip(colonIdx + 1).ToList();

        return zoneWords;
    }
}
