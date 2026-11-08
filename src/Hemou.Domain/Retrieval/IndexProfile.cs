namespace Hemou.Domain.Retrieval;

public sealed record IndexProfile
{
    public IndexProfile(
        string name,
        string embeddingModel,
        int embeddingDimensions,
        string fullTextConfig,
        ChunkingBudget chunking,
        double vectorWeight = 0.6,
        double lexicalWeight = 0.4)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(embeddingModel);
        ArgumentException.ThrowIfNullOrWhiteSpace(fullTextConfig);
        ArgumentNullException.ThrowIfNull(chunking);

        if (embeddingDimensions <= 0)
            throw new ArgumentOutOfRangeException(nameof(embeddingDimensions), "EmbeddingDimensions must be positive.");

        Name = name;
        EmbeddingModel = embeddingModel;
        EmbeddingDimensions = embeddingDimensions;
        FullTextConfig = fullTextConfig;
        Chunking = chunking;
        VectorWeight = vectorWeight;
        LexicalWeight = lexicalWeight;
    }

    public string Name { get; }
    public string EmbeddingModel { get; }
    public int EmbeddingDimensions { get; }
    public string FullTextConfig { get; }
    public ChunkingBudget Chunking { get; }
    public double VectorWeight { get; }
    public double LexicalWeight { get; }
}
