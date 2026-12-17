namespace Hemou.Infrastructure.SoftwareKnowledge.Persistence;

internal sealed class SnapshotRow
{
    public string RepositoryName { get; init; } = string.Empty;
    public string RelativePath { get; init; } = string.Empty;
    public string CommitSha { get; init; } = string.Empty;
    public string Language { get; init; } = string.Empty;
    public int LineCount { get; init; }
    public string BlobStorageKey { get; init; } = string.Empty;
}
