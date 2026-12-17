namespace Hemou.Application.Evaluation.Contracts;

public interface IEvalReingestProbe
{
    Task<int?> MeasureUnchangedReingestEmbeddingCallsAsync(CancellationToken cancellationToken = default);
}
