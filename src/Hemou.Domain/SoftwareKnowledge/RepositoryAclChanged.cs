using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed record RepositoryAclChanged(
    Guid RepositoryId,
    string RepositoryName,
    string AclFingerprint,
    IReadOnlyList<string> AllowedPrincipals,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
