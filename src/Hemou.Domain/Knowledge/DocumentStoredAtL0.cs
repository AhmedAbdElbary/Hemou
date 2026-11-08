using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed record DocumentStoredAtL0(
    Guid DocumentId,
    string Source,
    string ExternalId,
    BlobHash BlobHash,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
