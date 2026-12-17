namespace Hemou.Domain.Evaluation;

public interface IEvalRunRepository
{
    void Add(EvalRun run);
    Task<EvalRun?> GetAsync(EvalRunId id, CancellationToken cancellationToken = default);
}
