using System.ComponentModel.DataAnnotations;

namespace Hemou.Api.Configuration;

public sealed class ChatSettings
{
    public const string SectionName = "Hemou:Chat";

    [Required] public string SystemPrompt { get; init; } = string.Empty;
    [Range(1, 100_000)] public int MaxMessageLength { get; init; }
    [Range(512, 128_000)] public int ContextWindowTokens { get; init; } = 4096;
    [Range(64, 16_000)] public int OutputReserveTokens { get; init; } = 512;
    [Range(0, 32_000)] public int MaxHistoryTokens { get; init; } = 1024;
    public double AbstentionRerankerThreshold { get; init; } = 0.0;
    [Range(0.0, 1.0)] public double AbstentionFallbackMinVectorScore { get; init; } = 0.35;
    public bool AbstentionFallbackRequireKeywordHit { get; init; } = true;
    [Range(0, 10)] public int MaxToolCallsPerTurn { get; init; } = 3;
    [Range(64, 16_000)] public int MaxToolResultTokens { get; init; } = 1024;
}