using System.Text.RegularExpressions;
using Hemou.Domain.Knowledge.Extraction;
using Hemou.Domain.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed partial class SpecHeaderFooterExtractor
{
    public IReadOnlyList<ExtractedFieldInput> Extract(
        ParsedDocument document,
        DocumentTypeDefinition typeDef)
    {
        if (!string.Equals(typeDef.Name, "TechnicalSpecification", StringComparison.OrdinalIgnoreCase))
            return [];

        var firstPage = document.Pages.FirstOrDefault();
        var pageWidth = firstPage?.Width is > 0 ? firstPage.Width : 595.0;
        var pageHeight = firstPage?.Height is > 0 ? firstPage.Height : 842.0;

        var headerText = string.Join('\n', document.Blocks.Where(b => b.Kind == ParsedBlockKind.Header).Select(b => b.Text));
        var bodyText = string.Join('\n', document.Blocks.Where(b => b.Kind != ParsedBlockKind.Footer).Select(b => b.Text));
        var combined = $"{headerText}\n{bodyText}";

        var results = new List<ExtractedFieldInput>();

        var specMatch = SpecHeaderRegex().Match(headerText);
        if (specMatch.Success)
        {
            results.Add(CreateField("spec_number", specMatch.Groups[1].Value, 0.92, pageWidth, pageHeight));
            results.Add(CreateField("revision", specMatch.Groups[2].Value, 0.92, pageWidth, pageHeight));
            results.Add(CreateField("project_code", specMatch.Groups[3].Value, 0.90, pageWidth, pageHeight));
        }

        var dateMatch = EffectiveDateRegex().Match(combined);
        if (dateMatch.Success)
        {
            results.Add(CreateField("effective_date", dateMatch.Groups[1].Value, 0.88, pageWidth, pageHeight));
        }

        return results;
    }

    private static ExtractedFieldInput CreateField(
        string name,
        string value,
        double confidence,
        double pageWidth,
        double pageHeight) =>
        new(
            name,
            value.Trim(),
            null,
            confidence,
            ExtractionMethod.Validator,
            1,
            BoundingBox.Create(0.05, 0.85, 0.95, 0.96, pageWidth, pageHeight),
            false);

    [GeneratedRegex(@"SPECIFICATION\s+([A-Za-z0-9\-]+)\s*\|\s*REV\s+([A-Za-z0-9]+)\s*\|\s*([A-Za-z0-9\-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex SpecHeaderRegex();

    [GeneratedRegex(@"Effective\s+Date:\s*([0-9]{4}-[0-9]{2}-[0-9]{2})", RegexOptions.IgnoreCase)]
    private static partial Regex EffectiveDateRegex();
}
