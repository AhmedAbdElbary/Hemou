using Hemou.Domain.SoftwareKnowledge;

namespace Hemou.Application.SoftwareKnowledge;

public sealed record SyncRepositoryOutcome(
    Guid RepositoryId,
    string RepositoryName,
    string CommitSha,
    RepositorySyncChange ChangeKind,
    int IndexedFiles,
    int RemovedFiles,
    int SkippedFiles,
    bool IsInitialSync = false);
