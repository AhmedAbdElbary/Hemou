using Hemou.Domain.Evaluation;

namespace Hemou.Application.Evaluation;

public interface IEvaluationRunner
{
    Task<EvalRun> ExecuteAsync(
        EvalMode mode,
        string? datasetPathOverride = null,
        CancellationToken cancellationToken = default);
}
