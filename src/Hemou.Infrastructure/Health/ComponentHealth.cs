namespace Hemou.Infrastructure.Health;

public sealed record ComponentHealth(
    string Status,
    string? Detail = null,
    IReadOnlyDictionary<string, object>? Metrics = null);
