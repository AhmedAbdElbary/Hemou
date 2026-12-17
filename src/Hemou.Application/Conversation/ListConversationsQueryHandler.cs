using Mediator;

namespace Hemou.Application.Conversation;

public sealed class ListConversationsQueryHandler(IConversationReadStore readStore)
    : IQueryHandler<ListConversationsQuery, IReadOnlyList<ConversationSummaryDto>>
{
    public async ValueTask<IReadOnlyList<ConversationSummaryDto>> Handle(
        ListConversationsQuery query,
        CancellationToken cancellationToken)
    {
        var owner = query.CallerPrincipals.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
        if (string.IsNullOrWhiteSpace(owner))
            return [];

        return await readStore.ListAsync(owner, cancellationToken);
    }
}
