using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Backplane;

public sealed class PostgresBackplaneOptions
{
    public const string SectionName = "Hemou:Backplane";

    public bool Enabled { get; init; } = true;

    [Range(1, 60)]
    public int ReconnectInitialDelaySeconds { get; init; } = 1;

    [Range(1, 300)]
    public int ReconnectMaxDelaySeconds { get; init; } = 30;

    [Range(1, 300)]
    public int KeepaliveIntervalSeconds { get; init; } = 15;
}
