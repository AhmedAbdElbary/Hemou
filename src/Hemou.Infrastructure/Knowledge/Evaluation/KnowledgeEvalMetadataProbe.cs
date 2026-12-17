using Hemou.Application.Evaluation.Contracts;
using Hemou.Application.Knowledge.Extraction;
using Hemou.Application.Knowledge.Formats;
using Hemou.Application.Knowledge.Parsing;
using Hemou.Domain.Knowledge.Formats;
using Hemou.Domain.Knowledge.Parsing;

namespace Hemou.Infrastructure.Knowledge.Evaluation;

public sealed class KnowledgeEvalMetadataProbe(
    IContentSniffer contentSniffer,
    IFormatRegistry formatRegistry,
    IDocumentParserResolver parserResolver,
    IMetadataExtractor metadataExtractor) : IEvalMetadataProbe
{
    public async Task<double?> MeasureFieldAccuracyAsync(
        IReadOnlyList<EvalFieldExpectation> expectations,
        CancellationToken cancellationToken = default)
    {
        if (expectations.Count == 0)
            return null;

        var total = 0;
        var matched = 0;

        foreach (var item in expectations)
        {
            if (item.ExpectedFields.Count == 0)
                continue;

            var fullPath = ResolveRepoRelativePath(item.RelativePath);
            var fileName = Path.GetFileName(fullPath);

            SniffResult sniff;
            await using (var sniffStream = File.OpenRead(fullPath))
            {
                sniff = await contentSniffer.SniffAsync(sniffStream, fileName, cancellationToken);
            }

            var decision = formatRegistry.Resolve(sniff.DeclaredExtension, sniff.DetectedMimeType, new FileInfo(fullPath).Length);
            if (!decision.IsSupported || decision.Definition is null)
            {
                total += item.ExpectedFields.Count;
                continue;
            }

            var parser = parserResolver.Resolve(decision.Definition);
            if (parser is null)
            {
                total += item.ExpectedFields.Count;
                continue;
            }

            ParseOutcome parseOutcome;
            await using (var parseStream = File.OpenRead(fullPath))
            {
                parseOutcome = await parser.ParseAsync(parseStream, new ParseRequest(fileName, decision.Definition), cancellationToken);
            }

            if (parseOutcome.Status != ParseStatus.Parsed || parseOutcome.Document is null)
            {
                total += item.ExpectedFields.Count;
                continue;
            }

            var extraction = await metadataExtractor.ExtractAsync(
                parseOutcome.Document,
                item.DocumentType,
                fileName,
                cancellationToken);

            var extractedMap = extraction.Fields.ToDictionary(
                f => f.FieldName,
                f => string.IsNullOrWhiteSpace(f.NormalizedValue) ? f.Value : f.NormalizedValue,
                StringComparer.OrdinalIgnoreCase);

            foreach (var (fieldName, expectedValue) in item.ExpectedFields)
            {
                total++;
                if (extractedMap.TryGetValue(fieldName, out var actualValue) &&
                    string.Equals(actualValue.Trim(), expectedValue.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    matched++;
                }
            }
        }

        return total == 0 ? null : (double)matched / total;
    }

    private static string ResolveRepoRelativePath(string path)
    {
        if (Path.IsPathRooted(path) && File.Exists(path))
            return path;

        if (File.Exists(path))
            return Path.GetFullPath(path);

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"Could not locate corpus file '{path}'.", path);
    }
}
