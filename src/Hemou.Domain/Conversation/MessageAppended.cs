using Hemou.SharedKernel;

namespace Hemou.Domain.Conversation;

public sealed record MessageAppended(
    Guid ConversationId,
    Guid MessageId,
    string Role,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
