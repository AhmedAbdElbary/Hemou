using Hemou.SharedKernel;

namespace Hemou.Domain.Conversation;

public sealed record ConversationCreated(
    Guid ConversationId,
    string OwnerPrincipal,
    DateTimeOffset OccurredAtUtc) : IDomainEvent;
