using Mediator;

namespace Hemou.Application.Conversation;

public sealed record ListConversationsQuery(IReadOnlyCollection<string> CallerPrincipals)
    : IQuery<IReadOnlyList<ConversationSummaryDto>>;
