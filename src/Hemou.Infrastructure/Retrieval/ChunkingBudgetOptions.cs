namespace Hemou.Infrastructure.Retrieval;

public sealed class ChunkingBudgetOptions
{
    public int TargetTokens { get; init; }
    public int MaxTokens { get; init; }
    public int OverlapTokens { get; init; }
}
