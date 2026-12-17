using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public interface ICodeUnitRepository
{
    Task<CodeUnit?> GetAsync(CodeUnitId id, CancellationToken cancellationToken = default);
    Task<CodeUnit?> GetByPathAsync(RepoId repositoryId, RelativePath relativePath, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CodeUnit>> ListByRepositoryAsync(RepoId repositoryId, CancellationToken cancellationToken = default);
    Task UpdateRepositoryAclAsync(RepoId repositoryId, AccessControlList acl, DateTimeOffset utcNow, CancellationToken cancellationToken = default);
    void Add(CodeUnit codeUnit);
    void Remove(CodeUnit codeUnit);
}
