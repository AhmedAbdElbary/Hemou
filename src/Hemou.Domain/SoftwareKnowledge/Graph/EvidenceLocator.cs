namespace Hemou.Domain.SoftwareKnowledge.Graph;

/// <summary>Commit-pinned file location backing a graph assertion or edge. The repository is the owning slice's.</summary>
public sealed record EvidenceLocator
{
    public EvidenceLocator(RelativePath path, CommitSha commitSha, LineRange lines)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(commitSha);
        ArgumentNullException.ThrowIfNull(lines);
        Path = path;
        CommitSha = commitSha;
        Lines = lines;
    }

    public RelativePath Path { get; }
    public CommitSha CommitSha { get; }
    public LineRange Lines { get; }
}