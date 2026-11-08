namespace Hemou.Application.Retrieval.Contracts;

public sealed record EmbeddingBatchResult(
    IReadOnlyList<float[]> Vectors,
    int CallCount);
