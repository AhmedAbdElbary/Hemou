using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record AdminChangeAuditedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    string ChangeType,
    string TargetResource,
    bool Changed,
    int PrincipalCount) : IIntegrationEvent
{
    public string EventType => "AdminChangeAudited";
    public int SchemaVersion => 1;
    public string ResourceId => TargetResource;
}
