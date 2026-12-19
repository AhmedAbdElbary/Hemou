using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed record ApiContractIndexed(
    Guid ApiContractId,
    Guid? RepositoryId,
    string RelativePath,
    string DependencyFingerprint,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;