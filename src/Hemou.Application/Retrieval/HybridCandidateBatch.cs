using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public sealed record HybridCandidateBatch(
    IReadOnlyList<RetrievalCandidate> VectorCandidates,
    IReadOnlyList<RetrievalCandidate> FtsCandidates,
    bool UsedExactFallback);
