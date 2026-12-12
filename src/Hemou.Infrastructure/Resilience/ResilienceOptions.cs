using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Resilience;

public sealed class ResilienceOptions
{
    public const string SectionName = "Hemou:Resilience";

    [Range(0, 10)]
    public int RetryCount { get; init; } = 2;

    [Range(10, 30_000)]
    public int BaseDelayMs { get; init; } = 200;

    [Range(0.05, 1.0)]
    public double CircuitBreakerFailureRatio { get; init; } = 0.5;

    [Range(1, 300)]
    public int BreakDurationSeconds { get; init; } = 30;

    [Range(1, 300)]
    public int RequestTimeoutSeconds { get; init; } = 15;
}
