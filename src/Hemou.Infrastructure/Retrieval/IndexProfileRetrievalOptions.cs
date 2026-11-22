namespace Hemou.Infrastructure.Retrieval;

public sealed class IndexProfileRetrievalOptions
{
    public double VectorWeight { get; init; } = 1.0;
    public double FtsWeight { get; init; } = 1.0;
    public int RrfK { get; init; } = 60;
    public int CandidateLimit { get; init; } = 40;
    public int FinalTopK { get; init; } = 10;
    public string HnswIterativeScanMode { get; init; } = "strict_order";
    public int? HnswMaxScanTuples { get; init; }
}
