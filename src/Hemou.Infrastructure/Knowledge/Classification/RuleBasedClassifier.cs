using System.Text.RegularExpressions;
using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Parsing;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Classification;

public sealed class RuleBasedClassifier(
    IDocumentTypeRegistry registry,
    IOptions<ClassificationOptions> options)
{
    public ClassificationResult? TryClassify(ParsedDocument document, string fileName)
    {
        var opts = options.Value;
        var fullText = string.Join('\n', document.Blocks.Select(b => b.Text));
        var headerText = string.Join('\n', document.Blocks.Where(b => b.Kind == ParsedBlockKind.Header).Select(b => b.Text));
        var extension = Path.GetExtension(fileName);

        string? bestType = null;
        var bestScore = 0.0;

        foreach (var typeDef in registry.GetAllTypes()
                     .OrderBy(t => string.Equals(t.Name, "Generic", StringComparison.OrdinalIgnoreCase) ? 1 : 0))
        {
            if (typeDef.ClassifierRules.Count == 0)
                continue;

            var matchedWeight = 0.0;
            var totalWeight = 0.0;

            foreach (var rule in typeDef.ClassifierRules)
            {
                var weight = rule.Weight > 0 ? rule.Weight : 1.0;
                totalWeight += weight;

                var matched = rule.Kind.Trim().ToLowerInvariant() switch
                {
                    "filenameregex" => Regex.IsMatch(fileName, rule.Pattern, RegexOptions.IgnoreCase),
                    "extension" => string.Equals(extension, rule.Pattern, StringComparison.OrdinalIgnoreCase),
                    "headercontains" => headerText.Contains(rule.Pattern, StringComparison.OrdinalIgnoreCase),
                    "textcontains" => fullText.Contains(rule.Pattern, StringComparison.OrdinalIgnoreCase),
                    _ => false
                };

                if (matched)
                    matchedWeight += weight;
            }

            if (matchedWeight <= 0)
                continue;

            var score = matchedWeight / totalWeight;
            if (score > bestScore)
            {
                bestScore = score;
                bestType = typeDef.Name;
            }
        }

        if (bestType is null || bestScore < 0.4)
            return null;

        var confidence = Math.Min(opts.RuleConfidence, 0.70 + (0.25 * bestScore));
        return new ClassificationResult(
            bestType,
            Math.Round(confidence, 4),
            ClassificationMethod.ConfigRule,
            opts.ClassifierVersion,
            NeedsReview: false);
    }
}
