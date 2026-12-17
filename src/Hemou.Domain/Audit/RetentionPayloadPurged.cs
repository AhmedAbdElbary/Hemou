using Hemou.SharedKernel;

namespace Hemou.Domain.Audit;

public sealed record RetentionPayloadPurged(
    Guid AuditEntryId,
    long SequenceNumber,
    int PurgedCount,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
