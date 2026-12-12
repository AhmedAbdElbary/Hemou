namespace Hemou.Application.SoftwareKnowledge;

/// <summary>
/// Immutable in-memory map of repository-relative path to committed file bytes for one commit.
/// Contract parsers resolve <c>$ref</c> targets and <c>.proto</c> imports exclusively from this bundle.
/// </summary>
public sealed class ContractSnapshotBundle
{
    private readonly Dictionary<string, ContractSnapshotFile> _files;

    public ContractSnapshotBundle(Guid? repositoryId, string? commitSha, IEnumerable<ContractSnapshotFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        RepositoryId = repositoryId;
        CommitSha = commitSha;
        _files = new Dictionary<string, ContractSnapshotFile>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var path = file.RelativePath.Replace('\\', '/');
            _files[path] = file with { RelativePath = path, Content = file.Content.ToArray() };
        }
    }

    public Guid? RepositoryId { get; }
    public string? CommitSha { get; }
    public IReadOnlyCollection<string> Paths => _files.Keys;

    public bool TryGetFile(string relativePath, out ContractSnapshotFile file)
    {
        if (_files.TryGetValue(relativePath, out var found))
        {
            file = found;
            return true;
        }

        file = null!;
        return false;
    }
}