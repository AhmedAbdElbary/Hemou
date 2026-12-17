namespace Hemou.Infrastructure.Retrieval;

public sealed class IndexProfileItemOptions
{
    public string EmbeddingModel { get; init; } = string.Empty;
    public int EmbeddingDimensions { get; init; }
    public string FullTextConfig { get; init; } = string.Empty;
    public ChunkingBudgetOptions Chunking { get; init; } = new();
    public IndexProfileRetrievalOptions Retrieval { get; init; } = new();
}
