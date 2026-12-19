using Hemou.Application.Common;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiContractAclChangedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string CorrelationId,
    Guid? RepositoryId,
    string SourceName,
    IReadOnlyList<Guid> ApiContractIds,
    IReadOnlyList<string> AllowedPrincipals,
    long AclVersion) : IIntegrationEvent
{
    public const string EventTypeName = "software_knowledge.api_contract_acl_changed.v1";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ResourceId => RepositoryId?.ToString() ?? SourceName;
}