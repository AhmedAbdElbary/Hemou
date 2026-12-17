namespace Hemou.Domain.Knowledge.Chunking;

public sealed record ChunkingBudget
{
    public ChunkingBudget(int targetTokens, int maxTokens, int overlapTokens)
    {
        if (overlapTokens < 0)
            throw new ArgumentOutOfRangeException(nameof(overlapTokens), "OverlapTokens cannot be negative.");
        if (targetTokens <= overlapTokens)
            throw new ArgumentException("TargetTokens must be greater than OverlapTokens.", nameof(targetTokens));
        if (maxTokens < targetTokens)
            throw new ArgumentException("MaxTokens must be greater than or equal to TargetTokens.", nameof(maxTokens));

        TargetTokens = targetTokens;
        MaxTokens = maxTokens;
        OverlapTokens = overlapTokens;
    }

    public int TargetTokens { get; }
    public int MaxTokens { get; }
    public int OverlapTokens { get; }
}
