using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge.Graph;

/// <summary>
/// Rebuilds the full service-graph slice owned by a repository after its code and contract sync. Not transactional
/// on its own: it runs inside the unit of work of the enclosing <see cref="SyncRepositoryCommand"/>.
/// <see cref="ChangedFiles"/> overlays the files changed by the current sync (not yet visible in the snapshot
/// tables); an empty list means an ACL-only change, which still rewrites the whole slice under the new ACL.
/// </summary>
public sealed record RebuildRepositoryGraphSliceCommand(
    Guid RepositoryId,
    string RepositoryName,
    string CommitSha,
    IReadOnlyList<string> AllowedPrincipals,
    long AclVersion,
    IReadOnlyList<GitSyncedFile> ChangedFiles,
    bool Removed = false) : ICommand<Result<RebuildRepositoryGraphSliceOutcome>>;