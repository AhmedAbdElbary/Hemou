using Hemou.Application.Common;

namespace Hemou.Application.Identity.Contracts;

public sealed record DataSubjectRequestActionedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    string SubjectId,
    string RequestType,
    Guid RequestId) : IIntegrationEvent
{
    public const string EventTypeName = "DataSubjectRequestActioned";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ResourceId => $"dsr:{RequestId:D}";
}
