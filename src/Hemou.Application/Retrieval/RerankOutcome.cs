using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public sealed record RerankOutcome(
    IReadOnlyList<RetrievalCandidate> Candidates,
    bool Reranked,
    bool TimedOut);
