namespace Hemou.Application.Retrieval.Contracts;

public interface IBatchEmbeddingService
{
    Task<EmbeddingBatchResult> EmbedAsync(
        IReadOnlyList<string> texts,
        string profileName,
        CancellationToken cancellationToken = default);
}
