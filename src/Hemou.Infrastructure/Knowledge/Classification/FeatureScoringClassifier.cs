using System.Text.RegularExpressions;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Parsing;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Classification;

public sealed partial class FeatureScoringClassifier(
    IDocumentTypeRegistry registry,
    IOptions<ClassificationOptions> options)
{
    public ClassificationResult? TryClassify(ParsedDocument document, string fileName)
    {
        var opts = options.Value;
        var fullText = string.Join('\n', document.Blocks.Select(b => b.Text));
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        if (registry.FindType("Drawing") is not null)
            scores["Drawing"] = ScoreDrawing(document, fullText);

        if (registry.FindType("TechnicalSpecification") is not null)
            scores["TechnicalSpecification"] = ScoreSpecification(document, fullText);

        if (registry.FindType("Certificate") is not null)
            scores["Certificate"] = ScoreCertificate(document, fullText);

        if (scores.Count == 0)
            return null;

        var best = scores.OrderByDescending(kv => kv.Value).First();
        if (best.Value < opts.FeatureThreshold)
            return null;

        return new ClassificationResult(
            best.Key,
            Math.Round(Math.Clamp(best.Value, 0.0, 0.94), 4),
            ClassificationMethod.FeatureScore,
            opts.ClassifierVersion,
            NeedsReview: false);
    }

    private static double ScoreDrawing(ParsedDocument document, string fullText)
    {
        var score = 0.0;
        var firstPage = document.Pages.FirstOrDefault();
        if (firstPage is not null && firstPage.Width > firstPage.Height)
            score += 0.25;

        if (firstPage is not null && firstPage.Words.Count is > 0 and < 350)
            score += 0.15;

        string[] labels = ["DWG NO", "REV:", "SCALE:", "DRAWN BY", "TITLE:", "BILL OF MATERIALS"];
        var hits = labels.Count(l => fullText.Contains(l, StringComparison.OrdinalIgnoreCase));
        score += Math.Min(0.60, hits * 0.15);

        return score;
    }

    private static double ScoreSpecification(ParsedDocument document, string fullText)
    {
        var score = 0.0;
        var firstPage = document.Pages.FirstOrDefault();
        if (firstPage is not null && firstPage.Height > firstPage.Width)
            score += 0.15;

        if (document.Blocks.Any(b => b.Kind is ParsedBlockKind.Header or ParsedBlockKind.Footer))
            score += 0.25;

        if (ClauseNumberRegex().IsMatch(fullText))
            score += 0.30;

        string[] keywords = ["SPECIFICATION", "SCOPE", "HYDROSTATIC", "ASME", "REVISION"];
        var hits = keywords.Count(k => fullText.Contains(k, StringComparison.OrdinalIgnoreCase));
        score += Math.Min(0.30, hits * 0.10);

        return score;
    }

    private static double ScoreCertificate(ParsedDocument document, string fullText)
    {
        var score = 0.0;
        var firstPage = document.Pages.FirstOrDefault();
        if (firstPage is not null && firstPage.Height > firstPage.Width)
            score += 0.10;

        string[] keywords =
        [
            "CERTIFICATE", "EN 10204", "HEAT", "LOT NUMBER", "MATERIAL GRADE", "INSPECTOR", "EXPIRY DATE", "ISSUE DATE"
        ];
        var hits = keywords.Count(k => fullText.Contains(k, StringComparison.OrdinalIgnoreCase));
        score += Math.Min(0.90, hits * 0.18);

        return score;
    }

    [GeneratedRegex(@"(?m)^\s*\d+(?:\.\d+){1,3}\s+[A-Za-z]")]
    private static partial Regex ClauseNumberRegex();
}
