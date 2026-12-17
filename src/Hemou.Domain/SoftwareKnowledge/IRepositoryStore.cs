namespace Hemou.Domain.SoftwareKnowledge;

public interface IRepositoryStore
{
    Task<Repository?> GetByIdAsync(RepoId id, CancellationToken cancellationToken = default);
    Task<Repository?> GetByNameAsync(string name, CancellationToken cancellationToken = default);
    void Add(Repository repository);
}
