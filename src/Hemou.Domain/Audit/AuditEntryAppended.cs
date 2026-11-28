using Hemou.SharedKernel;

namespace Hemou.Domain.Audit;

public sealed record AuditEntryAppended(
    Guid AuditEntryId,
    long SequenceNumber,
    string ActionType,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
