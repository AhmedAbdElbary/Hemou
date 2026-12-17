using Mediator;

namespace Hemou.Application.Conversation;

public sealed record GetConversationQuery(
    Guid ConversationId,
    IReadOnlyCollection<string> CallerPrincipals)
    : IQuery<ConversationDetailDto?>;
