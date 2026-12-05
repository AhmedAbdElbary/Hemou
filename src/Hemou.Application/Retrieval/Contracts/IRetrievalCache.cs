namespace Hemou.Application.Retrieval.Contracts;

public interface IRetrievalCache
{
    bool TryGet(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        out HybridSearchResult? result);

    void Set(
        string query,
        IReadOnlyCollection<string> callerPrincipals,
        string filterKey,
        string profileName,
        string embeddingModel,
        string indexVersion,
        HybridSearchResult result);

    void InvalidateAll();
}
