namespace Hemou.Application.Audit;

public sealed record AuditEntryDto(
    long SequenceNumber,
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string ActionType,
    string CorrelationId,
    string ResourceId,
    string PayloadDigest,
    string PrevHash,
    string EntryHash,
    int ChainVersion,
    string? PayloadJson);
