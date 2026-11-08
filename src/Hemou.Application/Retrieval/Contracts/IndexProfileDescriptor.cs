namespace Hemou.Application.Retrieval.Contracts;

public sealed record IndexProfileDescriptor(
    string Name,
    string EmbeddingModel,
    int EmbeddingDimensions,
    string FullTextConfig,
    int TargetTokens,
    int MaxTokens,
    int OverlapTokens);
