using Hemou.Application.Common;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiContractRemovedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string CorrelationId,
    Guid ApiContractId,
    Guid? RepositoryId,
    string SourceName,
    string RelativePath,
    long AclVersion) : IIntegrationEvent
{
    public const string EventTypeName = "software_knowledge.api_contract_removed.v1";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ResourceId => ApiContractId.ToString();
}