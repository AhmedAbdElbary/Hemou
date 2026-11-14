using Hemou.Application.Knowledge.Intelligence;
using Hemou.Domain.Knowledge.Chunking;
using Hemou.Domain.Knowledge.Classification;
using Hemou.Domain.Knowledge.Parsing;
using Microsoft.Extensions.Options;

namespace Hemou.Infrastructure.Knowledge.Classification;

public sealed class LayeredDocumentClassifier(
    IDocumentTypeRegistry registry,
    IOptions<ClassificationOptions> options,
    RuleBasedClassifier ruleBased,
    FeatureScoringClassifier featureScoring,
    LlmFallbackClassifier llmFallback) : IDocumentClassifier
{
    public string ClassifierVersion => options.Value.ClassifierVersion;

    public string Classify(ParsedDocument document, string fileName) =>
        ClassifyAsync(document, fileName).GetAwaiter().GetResult().DocumentType;

    public async Task<ClassificationResult> ClassifyAsync(
        ParsedDocument document,
        string fileName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var ruleResult = ruleBased.TryClassify(document, fileName);
        if (ruleResult is not null && !IsBelowThreshold(ruleResult))
            return ruleResult;

        var featureResult = featureScoring.TryClassify(document, fileName);
        if (featureResult is not null && !IsBelowThreshold(featureResult))
            return featureResult;

        var llmResult = await llmFallback.ClassifyAsync(document, fileName, cancellationToken);
        if (llmResult.NeedsReview && featureResult is not null)
        {
            return featureResult with { NeedsReview = true };
        }

        if (llmResult.NeedsReview && ruleResult is not null)
        {
            return ruleResult with { NeedsReview = true };
        }

        return llmResult;
    }

    private bool IsBelowThreshold(ClassificationResult result)
    {
        var typeDef = registry.FindType(result.DocumentType);
        var threshold = typeDef?.ConfidenceThreshold ?? registry.DefaultConfidenceThreshold;
        return result.Confidence < threshold;
    }
}
