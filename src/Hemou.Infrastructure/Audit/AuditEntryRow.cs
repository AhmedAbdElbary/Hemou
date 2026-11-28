namespace Hemou.Infrastructure.Audit;

public sealed class AuditEntryRow
{
    public Guid Id { get; init; }
    public long SequenceNumber { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }
    public string ActorPrincipal { get; init; } = string.Empty;
    public string ActionType { get; init; } = string.Empty;
    public string CorrelationId { get; init; } = string.Empty;
    public string ResourceId { get; init; } = string.Empty;
    public Guid? SourceEventId { get; init; }
    public string PayloadDigest { get; init; } = string.Empty;
    public string PrevHash { get; init; } = string.Empty;
    public string EntryHash { get; init; } = string.Empty;
    public int ChainVersion { get; init; }
    public string? SurvivingPayloadJson { get; init; }
}
