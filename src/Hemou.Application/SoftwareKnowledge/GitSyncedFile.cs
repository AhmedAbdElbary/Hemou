namespace Hemou.Application.SoftwareKnowledge;

public sealed record GitSyncedFile(
    string RelativePath,
    GitSyncFileChangeKind ChangeKind,
    string? FileHash,
    string? Language,
    int LineCount,
    byte[]? ContentBytes);
