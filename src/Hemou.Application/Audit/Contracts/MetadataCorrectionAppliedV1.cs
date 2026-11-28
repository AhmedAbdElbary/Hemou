using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record MetadataCorrectionAppliedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    Guid ReviewItemId,
    Guid DocumentId,
    string Decision,
    string? FieldName,
    string? CorrectedValueHash) : IIntegrationEvent
{
    public string EventType => "MetadataCorrectionApplied";
    public int SchemaVersion => 1;
    public string ResourceId => $"document:{DocumentId:D}";
}
