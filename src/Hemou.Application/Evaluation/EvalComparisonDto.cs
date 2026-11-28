namespace Hemou.Application.Evaluation;

public sealed record EvalComparisonDto(
    EvalRunSummaryDto Baseline,
    EvalRunSummaryDto Candidate,
    IReadOnlyList<MetricDeltaDto> Deltas);
