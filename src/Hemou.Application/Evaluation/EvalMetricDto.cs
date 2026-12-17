namespace Hemou.Application.Evaluation;

public sealed record EvalMetricDto(
    string Name,
    double? Value,
    double? Threshold,
    string Outcome,
    string? Note = null);
