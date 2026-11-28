namespace Hemou.Application.Evaluation;

public sealed record EvalRunDetailDto(
    EvalRunSummaryDto Summary,
    IReadOnlyList<EvalResultDto> Results);
