namespace Hemou.Infrastructure.Admin;

public sealed record AdminIndexProfileDto(
    string Name,
    string EmbeddingModel,
    int EmbeddingDimensions,
    string FullTextConfig,
    int TargetTokens,
    int MaxTokens,
    int OverlapTokens);
