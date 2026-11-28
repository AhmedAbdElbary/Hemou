namespace Hemou.Domain.Conversation;

public sealed class Message
{
    private readonly List<Citation> _citations = [];

    private Message()
    {
        Role = string.Empty;
        Content = string.Empty;
    }

    internal Message(
        Guid id,
        Guid conversationId,
        string role,
        string content,
        DateTimeOffset createdAtUtc,
        IEnumerable<Citation>? citations = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Message ID cannot be empty.", nameof(id));
        if (string.IsNullOrWhiteSpace(role))
            throw new ArgumentException("Role cannot be empty.", nameof(role));

        Id = id;
        ConversationId = conversationId;
        Role = role.Trim();
        Content = content ?? string.Empty;
        CreatedAtUtc = createdAtUtc;

        if (citations is not null)
            _citations.AddRange(citations);
    }

    public Guid Id { get; private set; }
    public Guid ConversationId { get; private set; }
    public string Role { get; private set; }
    public string Content { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public IReadOnlyList<Citation> Citations => _citations;

    public void LoadCitations(IEnumerable<Citation> citations)
    {
        _citations.Clear();
        _citations.AddRange(citations);
    }

    public Feedback SubmitFeedback(
        string userPrincipal,
        FeedbackRating rating,
        string? reasonTag,
        string? comment,
        DateTimeOffset? createdAtUtc = null)
    {
        if (!string.Equals(Role, "assistant", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Feedback can only be submitted on assistant messages.");

        return new Feedback(userPrincipal, rating, reasonTag, comment, createdAtUtc ?? DateTimeOffset.UtcNow);
    }
}
