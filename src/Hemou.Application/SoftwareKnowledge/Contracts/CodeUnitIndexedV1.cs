using Hemou.Application.Common;

namespace Hemou.Application.SoftwareKnowledge.Contracts;

public sealed record CodeUnitIndexedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string ActorPrincipal,
    string CorrelationId,
    Guid CodeUnitId,
    Guid RepositoryId,
    string RepositoryName,
    string RelativePath,
    string CommitSha,
    string Language,
    IReadOnlyList<string> AllowedPrincipals,
    long AclVersion,
    IReadOnlyList<CodeUnitChunkPayloadV1>? Chunks = null) : IIntegrationEvent
{
    public const string EventTypeName = "software_knowledge.code_unit_indexed.v1";

    public string EventType => EventTypeName;
    public int SchemaVersion => 1;
    public string ResourceId => CodeUnitId.ToString();
}
