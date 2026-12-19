namespace Hemou.Infrastructure.Retrieval;

public sealed class GraphRagOptions
{
    public const string SectionName = "Hemou:Retrieval:GraphRag";

    public bool Enabled { get; set; } = true;

    public int DefaultDepth { get; set; } = 2;

    public int MaxSeeds { get; set; } = 3;

    public int MaxEvidenceHits { get; set; } = 8;
}
