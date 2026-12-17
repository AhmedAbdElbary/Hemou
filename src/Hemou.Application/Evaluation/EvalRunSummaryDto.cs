namespace Hemou.Application.Evaluation;

public sealed record EvalRunSummaryDto(
    Guid Id,
    DateTimeOffset RunAtUtc,
    string Mode,
    string DatasetVersion,
    string ModelName,
    string PromptVersion,
    string IndexVersion,
    string Status,
    bool RegressionDetected,
    IReadOnlyList<EvalMetricDto> Metrics);
