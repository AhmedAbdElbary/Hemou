using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

internal sealed record BranchResult(
    IReadOnlyList<RetrievalCandidate> Candidates,
    bool UsedExactFallback,
    bool Reranked,
    bool TimedOut,
    int FinalTopK,
    bool DegradedToKeywordOnly = false);