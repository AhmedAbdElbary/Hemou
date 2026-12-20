namespace Hemou.Infrastructure.Retrieval;

public sealed class GraphRagOptions
{
    public const string SectionName = "Hemou:Retrieval:GraphRag";

    public bool Enabled { get; set; } = true;

    public int DefaultMaxDepth { get; set; } = 2;

    public int MaxSeeds { get; set; } = 3;

    public int MaxExpandedChunks { get; set; } = 8;
}
