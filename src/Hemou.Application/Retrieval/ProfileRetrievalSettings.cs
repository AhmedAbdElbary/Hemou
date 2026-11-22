namespace Hemou.Application.Retrieval;

public sealed record ProfileRetrievalSettings(
    double VectorWeight,
    double FtsWeight,
    int RrfK,
    int CandidateLimit,
    int FinalTopK,
    string HnswIterativeScanMode,
    int HnswMaxScanTuples,
    int HnswEfSearch);
