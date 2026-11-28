namespace Hemou.Application.Evaluation;

public sealed record MetricDeltaDto(
    string Name,
    double? BaselineValue,
    double? CandidateValue,
    double? Delta,
    string BaselineOutcome,
    string CandidateOutcome);
