using Hemou.Domain.Retrieval;

namespace Hemou.Application.Retrieval;

public sealed record HybridReadStoreRequest(
    string QueryText,
    float[] QueryEmbedding,
    string IndexProfile,
    IReadOnlyCollection<string> CallerPrincipals,
    RetrievalFilter Filter,
    int CandidateLimit,
    int? HnswEfSearchOverride = null,
    int? HnswMaxScanTuplesOverride = null);
