using Hemou.SharedKernel;

namespace Hemou.Domain.SoftwareKnowledge;

public sealed record CodeUnitIndexed(
    Guid CodeUnitId,
    Guid RepositoryId,
    string RelativePath,
    string CommitSha,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
