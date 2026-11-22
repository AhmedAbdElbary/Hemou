using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Classification;

public sealed class ClassificationOptions
{
    public const string SectionName = "Hemou:DocumentIntelligence:Classification";

    public string ClassifierVersion { get; init; } = "1.0.0";

    [Range(0.01, 1.0)]
    public double RuleConfidence { get; init; } = 0.95;

    [Range(0.01, 1.0)]
    public double FeatureThreshold { get; init; } = 0.65;

    public bool EnableLlmFallback { get; init; } = true;

    [Range(100, 20_000)]
    public int LlmMaxInputChars { get; init; } = 1500;

    [Range(1, 120)]
    public int LlmTimeoutSeconds { get; init; } = 10;
}
