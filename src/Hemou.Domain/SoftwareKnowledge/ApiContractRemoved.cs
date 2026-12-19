using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed record ApiContractRemoved(
    Guid ApiContractId,
    Guid? RepositoryId,
    string RelativePath,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;