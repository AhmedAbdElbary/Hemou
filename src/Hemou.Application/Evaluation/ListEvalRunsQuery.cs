using Mediator;

namespace Hemou.Application.Evaluation;

public sealed record ListEvalRunsQuery(int Limit = 50) : IQuery<IReadOnlyList<EvalRunSummaryDto>>;
