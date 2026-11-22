using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;

namespace Hemou.Infrastructure.Knowledge.Extraction;

public sealed class MetadataAccuracyBenchmark(
    IDocumentParser pdfParser,
    IMetadataExtractor metadataExtractor)
{
    public async Task<MetadataBenchmarkReport> RunAsync(
        string corpusRoot,
        IReadOnlyList<(string RelativePath, string DocumentType, IReadOnlyDictionary<string, string> ExpectedMetadata)> entries,
        CancellationToken cancellationToken = default)
    {
        var pdfFormat = new FormatDefinition("pdf", [".pdf"], ["application/pdf"], true, null, "PdfPig");
        var totalByField = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var matchedByField = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var (relativePath, documentType, expected) in entries)
        {
            var fullPath = Path.Combine(corpusRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
            await using var stream = File.OpenRead(fullPath);
            var parseOutcome = await pdfParser.ParseAsync(
                stream,
                new ParseRequest(Path.GetFileName(fullPath), pdfFormat),
                cancellationToken);

            var extraction = await metadataExtractor.ExtractAsync(
                parseOutcome.Document!,
                documentType,
                Path.GetFileName(fullPath),
                cancellationToken);

            var extractedMap = extraction.Fields.ToDictionary(
                f => f.FieldName,
                f => string.IsNullOrWhiteSpace(f.NormalizedValue) ? f.Value : f.NormalizedValue,
                StringComparer.OrdinalIgnoreCase);

            foreach (var (fieldName, expectedValue) in expected)
            {
                totalByField[fieldName] = totalByField.GetValueOrDefault(fieldName) + 1;
                if (extractedMap.TryGetValue(fieldName, out var actualValue) &&
                    string.Equals(actualValue.Trim(), expectedValue.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    matchedByField[fieldName] = matchedByField.GetValueOrDefault(fieldName) + 1;
                }
            }
        }

        var summaries = totalByField
            .OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv =>
            {
                var matched = matchedByField.GetValueOrDefault(kv.Key);
                var acc = kv.Value == 0 ? 1.0 : (double)matched / kv.Value;
                return new FieldAccuracySummary(kv.Key, kv.Value, matched, acc);
            })
            .ToArray();

        var totalExpected = summaries.Sum(s => s.TotalExpected);
        var totalMatched = summaries.Sum(s => s.Matched);
        var overall = totalExpected == 0 ? 1.0 : (double)totalMatched / totalExpected;
        var minField = summaries.Length == 0 ? 1.0 : summaries.Min(s => s.Accuracy);

        return new MetadataBenchmarkReport(summaries, overall, minField);
    }
}
