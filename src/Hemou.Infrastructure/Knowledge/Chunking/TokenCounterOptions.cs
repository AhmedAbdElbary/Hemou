using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Knowledge.Chunking;

public sealed class TokenCounterOptions
{
    public const string SectionName = "Hemou:Knowledge:TokenCounter";

    [Range(1.0, 10.0)]
    public double CharsPerToken { get; init; } = 3.5;

    [Range(0.0, 1.0)]
    public double SafetyMarginRatio { get; init; } = 0.05;
}
