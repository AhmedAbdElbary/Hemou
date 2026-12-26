using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record AccessReviewExportedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    string Format,
    string RetentionPolicyVersion,
    int RoleCount,
    int PrincipalAclGrantCount,
    int ObservedPrincipalCount) : IIntegrationEvent
{
    public string EventType => "AccessReviewExported";
    public int SchemaVersion => 1;
    public string ResourceId => "compliance:access-review";
}
