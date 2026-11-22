namespace Hemou.Infrastructure.Retrieval.Reranking;

public interface ICrossEncoderScorer
{
    Task<float[]> ScoreAsync(
        string query,
        IReadOnlyList<string> documents,
        int maxSequenceLength,
        CancellationToken cancellationToken = default);
}
