namespace Hemou.Application.Evaluation;

public interface IEvalReadStore
{
    Task<IReadOnlyList<EvalRunSummaryDto>> ListRunsAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task<EvalRunDetailDto?> GetRunAsync(Guid id, CancellationToken cancellationToken = default);
}
