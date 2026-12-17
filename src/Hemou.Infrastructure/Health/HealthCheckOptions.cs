using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Health;

public sealed class HealthCheckOptions
{
    public const string SectionName = "Hemou:Health";

    [Range(1, 60)]
    public int AiTimeoutSeconds { get; init; } = 5;

    [Range(1, 60)]
    public int DatabaseTimeoutSeconds { get; init; } = 5;
}
