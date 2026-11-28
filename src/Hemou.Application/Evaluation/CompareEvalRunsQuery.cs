using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Evaluation;

public sealed record CompareEvalRunsQuery(Guid BaselineRunId, Guid CandidateRunId)
    : IQuery<Result<EvalComparisonDto>>;
