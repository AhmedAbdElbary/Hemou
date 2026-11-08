namespace Hemou.Domain.Retrieval;

public sealed record IndexProfile(
    string Name,
    string EmbeddingModel,
    int EmbeddingDimensions,
    double VectorWeight = 0.6,
    double LexicalWeight = 0.4);
