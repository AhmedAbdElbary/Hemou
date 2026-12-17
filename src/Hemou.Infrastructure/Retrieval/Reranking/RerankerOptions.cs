using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Retrieval.Reranking;

public sealed class RerankerOptions
{
    public const string SectionName = "Hemou:Retrieval:Reranker";

    public bool Enabled { get; init; }

    public string ModelPath { get; init; } = "/models/reranker";

    public string ExpectedModelSha256 { get; init; } = string.Empty;

    public string ExpectedTokenizerSha256 { get; init; } = string.Empty;

    public string ExpectedConfigSha256 { get; init; } = string.Empty;

    [Range(1, 50)]
    public int MaxCandidates { get; init; } = 16;

    [Range(32, 512)]
    public int MaxSequenceLength { get; init; } = 256;

    [Range(1, 16)]
    public int IntraOpThreads { get; init; } = 2;

    [Range(1, 8)]
    public int MaxConcurrency { get; init; } = 1;

    [Range(1, 50)]
    public int TopN { get; init; } = 10;

    [Range(0.1, 60.0)]
    public double TimeoutSeconds { get; init; } = 2.0;
}
