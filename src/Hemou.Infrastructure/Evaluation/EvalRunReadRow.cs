namespace Hemou.Infrastructure.Evaluation;

public sealed class EvalRunReadRow
{
    public Guid Id { get; init; }
    public DateTimeOffset RunAtUtc { get; init; }
    public string Mode { get; init; } = string.Empty;
    public string DatasetVersion { get; init; } = string.Empty;
    public string ModelName { get; init; } = string.Empty;
    public string PromptVersion { get; init; } = string.Empty;
    public string IndexVersion { get; init; } = string.Empty;
    public string MetricsJson { get; init; } = "{}";
    public string Status { get; init; } = string.Empty;
    public bool RegressionDetected { get; init; }
}
