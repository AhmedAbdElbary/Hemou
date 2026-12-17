namespace Hemou.Infrastructure.Health;

public sealed record SystemHealthReport(
    string Status,
    IReadOnlyDictionary<string, ComponentHealth> Components);
