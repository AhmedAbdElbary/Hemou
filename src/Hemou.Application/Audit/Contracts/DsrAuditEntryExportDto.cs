namespace Hemou.Application.Audit.Contracts;

public sealed record DsrAuditEntryExportDto(
    long SequenceNumber,
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string ActionType,
    string CorrelationId,
    string ResourceId);
