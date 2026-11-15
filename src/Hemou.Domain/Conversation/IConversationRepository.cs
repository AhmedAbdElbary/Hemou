namespace Hemou.Domain.Conversation;

public interface IConversationRepository
{
    Task<Conversation?> GetAsync(Guid id, CancellationToken cancellationToken = default);
    void Add(Conversation conversation);
    void Remove(Conversation conversation);
}
