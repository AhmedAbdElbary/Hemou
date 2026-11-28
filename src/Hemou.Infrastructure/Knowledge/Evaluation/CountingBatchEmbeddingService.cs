using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Infrastructure.Knowledge.Evaluation;

public sealed class CountingBatchEmbeddingService(IBatchEmbeddingService inner) : IBatchEmbeddingService
{
    private int _callCount;

    public int CallCount => Volatile.Read(ref _callCount);

    public void Reset() => Interlocked.Exchange(ref _callCount, 0);

    public Task<EmbeddingBatchResult> EmbedAsync(
        IReadOnlyList<string> texts,
        string profileName,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _callCount);
        return inner.EmbedAsync(texts, profileName, cancellationToken);
    }
}
