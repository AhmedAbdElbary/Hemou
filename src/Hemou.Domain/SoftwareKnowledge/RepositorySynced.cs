using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed record RepositorySynced(
    Guid RepositoryId,
    string RepositoryName,
    string CommitSha,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
