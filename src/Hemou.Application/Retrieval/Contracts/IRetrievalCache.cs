namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalCache
{
    bool TryGet(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        out HybridSearchResult? result);

    void Set(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        HybridSearchResult result);

    void InvalidateAll();
}
