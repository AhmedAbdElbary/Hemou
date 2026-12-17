namespace Hemou.Application.Evaluation;

public sealed record EvalResultDto(
    Guid Id,
    string QuestionId,
    string MetricsJson,
    bool Passed);
