namespace Hemou.Domain.SoftwareKnowledge;

public interface IApiContractRepository
{
    Task<ApiContract?> GetByPathAsync(RepoId repositoryId, RelativePath relativePath, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ApiContract>> ListByRepositoryAsync(RepoId repositoryId, CancellationToken cancellationToken = default);
    void Add(ApiContract contract);
    void Remove(ApiContract contract);
}