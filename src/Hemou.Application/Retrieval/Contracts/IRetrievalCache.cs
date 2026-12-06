namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalCache
{
    long CurrentEpoch { get; }

    bool TryGet(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        out HybridSearchResult? result);

    bool TrySet(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        long expectedEpoch,
        HybridSearchResult result);

    void InvalidateAll();
}
