namespace Hemou.Application.Evaluation.Contracts;

public interface IEvalMetadataProbe
{
    Task<double?> MeasureFieldAccuracyAsync(
        IReadOnlyList<EvalFieldExpectation> expectations,
        CancellationToken cancellationToken = default);
}
