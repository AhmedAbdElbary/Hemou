using Hemou.Application.Common;

namespace Hemou.Application.Audit.Contracts;

public sealed record ChatTurnCompletedV1(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string CorrelationId,
    string ActorPrincipal,
    Guid ConversationId,
    Guid UserMessageId,
    Guid AssistantMessageId,
    string ModelId,
    bool Abstained,
    int CitationCount) : IIntegrationEvent
{
    public string EventType => "ChatTurnCompleted";
    public int SchemaVersion => 1;
    public string ResourceId => $"conversation:{ConversationId:D}";
}
