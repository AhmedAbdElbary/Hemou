using Hemou.Application.Common;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record RepositoryAclChangedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string CorrelationId,
    Guid RepositoryId,
    string RepositoryName,
    string AclFingerprint,
    IReadOnlyList<string> AllowedPrincipals,
    IReadOnlyList<Guid> CodeUnitIds,
    long AclVersion) : IIntegrationEvent
{
    public const string EventTypeName = "software_knowledge.repository_acl_changed.v1";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ResourceId => RepositoryId.ToString();
}
