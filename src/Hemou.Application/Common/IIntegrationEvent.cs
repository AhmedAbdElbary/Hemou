namespace Hemou.Application.Common;

public interface IIntegrationEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredAtUtc { get; }
    string EventType { get; }
    int SchemaVersion { get; }
    string ActorPrincipal { get; }
    string CorrelationId { get; }
    string ResourceId { get; }
}
