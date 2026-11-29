using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed record CodeUnitRemoved(
    Guid CodeUnitId,
    Guid RepositoryId,
    string RelativePath,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
