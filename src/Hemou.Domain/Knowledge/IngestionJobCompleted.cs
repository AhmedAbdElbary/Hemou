using Hemou.SharedKernel;

namespace Hemou.Domain.Knowledge;

public sealed record IngestionJobCompleted(
    Guid JobId,
    string Source,
    IngestionJobKind Kind,
    IngestionJobStatus Status,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
