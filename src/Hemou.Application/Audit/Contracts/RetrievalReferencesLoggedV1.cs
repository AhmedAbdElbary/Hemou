using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record RetrievalReferencesLoggedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    Guid ConversationId,
    Guid MessageId,
    IReadOnlyList<Guid> DocumentIds,
    IReadOnlyList<Guid> ChunkIds,
    string QueryKind) : IIntegrationEvent
{
    public string EventType => "RetrievalReferencesLogged";
    public int SchemaVersion => 1;
    public string ResourceId => $"message:{MessageId:D}";
}
