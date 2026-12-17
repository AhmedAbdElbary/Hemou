namespace Hemou.Application.Conversation;

public interface IConversationReadStore
{
    Task<IReadOnlyList<ConversationSummaryDto>> ListAsync(
        string ownerPrincipal,
        CancellationToken cancellationToken = default);

    Task<ConversationDetailDto?> GetAsync(
        Guid conversationId,
        string ownerPrincipal,
        CancellationToken cancellationToken = default);
}
