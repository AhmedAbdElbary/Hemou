using Hemou.Application.Common;
using Hemou.Domain.Evaluation;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Evaluation;

public sealed record RunEvaluationCommand(
    EvalMode Mode = EvalMode.Smoke,
    string? DatasetPathOverride = null) : ICommand<Result<EvalRunSummaryDto>>, ITransactionalCommand;
