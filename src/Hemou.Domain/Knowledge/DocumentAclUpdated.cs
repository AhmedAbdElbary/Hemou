using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed record DocumentAclUpdated(
    Guid DocumentId,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
