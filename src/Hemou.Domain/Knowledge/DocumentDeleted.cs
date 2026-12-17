using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed record DocumentDeleted(
    Guid DocumentId,
    BlobHash BlobHash,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
