using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.SoftwareKnowledge;

/// <summary>
/// Synchronizes the API contracts of a repository after its code sync. Not transactional on its own: it runs
/// inside the unit of work of the enclosing <see cref="SyncRepositoryCommand"/>.
/// An empty <see cref="ChangedFiles"/> list means an ACL-only change (no re-parse).
/// </summary>
public sealed record SyncRepositoryContractsCommand(
    Guid RepositoryId,
    string RepositoryName,
    string CommitSha,
    IReadOnlyList<string> AllowedPrincipals,
    long AclVersion,
    IReadOnlyList<GitSyncedFile> ChangedFiles,
    string ActorPrincipal,
    string CorrelationId) : ICommand<Result<SyncRepositoryContractsOutcome>>;