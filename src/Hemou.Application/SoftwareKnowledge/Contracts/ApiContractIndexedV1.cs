using Hemou.Application.Common;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record ApiContractIndexedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string CorrelationId,
    Guid ApiContractId,
    Guid? RepositoryId,
    string SourceName,
    string RelativePath,
    string? CommitSha,
    string ContractKind,
    string SpecVersion,
    string? DocumentVersion,
    string? Title,
    string FileHash,
    string DependencyFingerprint,
    string SecuritySchemesJson,
    IReadOnlyList<string> AllowedPrincipals,
    long AclVersion,
    IReadOnlyList<ApiOperationPayloadV1> Operations) : IIntegrationEvent
{
    public const string EventTypeName = "software_knowledge.api_contract_indexed.v1";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ResourceId => ApiContractId.ToString();
}