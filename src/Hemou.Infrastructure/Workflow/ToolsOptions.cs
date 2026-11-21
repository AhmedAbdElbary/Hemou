using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Workflow;

public sealed class ToolsOptions
{
    public const string SectionName = "Hemou:Tools";

    [Required, Url]
    public string InternalApiBaseUrl { get; init; } = "http://localhost:5050";

    [Range(1, 120)]
    public int TimeoutSeconds { get; init; } = 10;

    [Range(1, 1000)]
    public int RateLimitPerMinute { get; init; } = 30;

    public string[] EnabledTools { get; init; } = [];

    [Required]
    public string TokenForwardingMode { get; init; } = "PassThrough";

    [Required]
    public string TargetAudience { get; init; } = "hemou-api";

    public string TokenExchangeEndpoint { get; init; } = string.Empty;

    public string TokenExchangeClientId { get; init; } = string.Empty;

    public string TokenExchangeClientSecret { get; init; } = string.Empty;
}
