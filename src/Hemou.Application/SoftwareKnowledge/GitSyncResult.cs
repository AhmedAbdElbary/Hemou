namespace Hemou.Application.SoftwareKnowledge;

public sealed record GitSyncResult(
    string CommitSha,
    bool IsFirstSync,
    IReadOnlyList<GitSyncedFile> ChangedFiles,
    int SkippedCount);
