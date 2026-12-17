namespace Hemou.Domain.Conversation;

public interface IConversationRepository
{
    Task<Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Conversation?> GetByMessageIdAsync(Guid messageId, CancellationToken cancellationToken = default);
    void Add(Conversation conversation);
    void Remove(Conversation conversation);
    Task SaveCitationsAsync(Guid messageId, IReadOnlyList<Citation> citations, CancellationToken cancellationToken = default);
    Task UpsertFeedbackAsync(Guid messageId, Feedback feedback, CancellationToken cancellationToken = default);
}
