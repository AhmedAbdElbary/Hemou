using Hemou.Application.Retrieval.Contracts;

namespace Hemou.Infrastructure.Caching;

internal sealed record RetrievalCacheEntry(
    HybridSearchResult Result,
    DateTimeOffset ExpiresAtUtc,
    long DbEpoch = 0);
