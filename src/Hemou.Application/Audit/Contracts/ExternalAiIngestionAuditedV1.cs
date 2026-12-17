using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record ExternalAiIngestionAuditedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string TraceId,
    string ProviderId,
    string ProviderKind,
    string Model,
    string Stage,
    string SourceName,
    Guid? DocumentId,
    long? InputTokens,
    long? OutputTokens,
    long LatencyMs,
    string Outcome,
    string? DenialReason) : IIntegrationEvent
{
    public string EventType => "ExternalAiIngestionAudited";
    public int SchemaVersion => 1;
    public string CorrelationId => TraceId;
    public string ActorPrincipal => "ingestion-worker";
    public string ResourceId => DocumentId?.ToString("D") ?? SourceName;
}
