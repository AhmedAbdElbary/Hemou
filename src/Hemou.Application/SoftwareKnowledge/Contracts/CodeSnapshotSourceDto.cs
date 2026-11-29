namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record CodeSnapshotSourceDto(
    string RepositoryName,
    string RelativePath,
    string CommitSha,
    string Language,
    int LineCount,
    string Content,
    IReadOnlyList<string> Lines);
