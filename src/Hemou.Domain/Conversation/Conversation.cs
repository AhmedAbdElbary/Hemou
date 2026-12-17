using Hemou.SharedKernel;

namespace Hemou.Domain.Conversation;

public sealed class Conversation : AggregateRoot<Guid>
{
    private readonly List<Message> _messages = [];

    private Conversation() : base(Guid.Empty)
    {
        OwnerPrincipal = string.Empty;
        Title = string.Empty;
    }

    private Conversation(
        Guid id,
        string ownerPrincipal,
        string title,
        DateTimeOffset nowUtc) : base(id)
    {
        OwnerPrincipal = ownerPrincipal;
        Title = title;
        CreatedAtUtc = nowUtc;
        UpdatedAtUtc = nowUtc;
        Version = 1;
    }

    public string OwnerPrincipal { get; private set; }
    public string Title { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public int Version { get; private set; }
    public IReadOnlyList<Message> Messages => _messages;

    public static Conversation Create(
        Guid id,
        string ownerPrincipal,
        string title,
        DateTimeOffset? nowUtc = null)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Conversation ID cannot be empty.", nameof(id));
        if (string.IsNullOrWhiteSpace(ownerPrincipal))
            throw new ArgumentException("OwnerPrincipal is required.", nameof(ownerPrincipal));
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Title cannot be empty.", nameof(title));

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var conversation = new Conversation(id, ownerPrincipal.Trim(), title.Trim(), timestamp);
        conversation.RaiseDomainEvent(new ConversationCreated(id, conversation.OwnerPrincipal, timestamp));
        return conversation;
    }

    public void EnsureOwner(string callerPrincipal)
    {
        if (string.IsNullOrWhiteSpace(callerPrincipal) ||
            !string.Equals(OwnerPrincipal, callerPrincipal.Trim(), StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"Principal '{callerPrincipal}' does not own conversation '{Id}'.");
        }
    }

    public void Rename(string callerPrincipal, string newTitle, DateTimeOffset? nowUtc = null)
    {
        EnsureOwner(callerPrincipal);

        if (string.IsNullOrWhiteSpace(newTitle))
            throw new ArgumentException("Title cannot be empty.", nameof(newTitle));

        Title = newTitle.Trim();
        UpdatedAtUtc = nowUtc ?? DateTimeOffset.UtcNow;
        Version++;
    }

    public void EnsureCanDelete(string callerPrincipal) => EnsureOwner(callerPrincipal);

    public Message AppendUserMessage(
        string callerPrincipal,
        Guid messageId,
        string content,
        DateTimeOffset? nowUtc = null)
    {
        EnsureOwner(callerPrincipal);

        if (string.IsNullOrWhiteSpace(content))
            throw new ArgumentException("Message content cannot be empty.", nameof(content));

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var message = new Message(messageId, Id, "user", content, timestamp);
        _messages.Add(message);
        UpdatedAtUtc = timestamp;
        Version++;
        RaiseDomainEvent(new MessageAppended(Id, messageId, "user", timestamp));
        return message;
    }

    public Message AppendAssistantMessage(
        string callerPrincipal,
        Guid messageId,
        string content,
        IReadOnlyList<Citation> citations,
        IReadOnlySet<Guid> verifiedEvidenceChunkIds,
        DateTimeOffset? nowUtc = null)
    {
        EnsureOwner(callerPrincipal);
        ArgumentNullException.ThrowIfNull(citations);
        ArgumentNullException.ThrowIfNull(verifiedEvidenceChunkIds);

        foreach (var citation in citations)
        {
            if (citation.ChunkId == Guid.Empty || !verifiedEvidenceChunkIds.Contains(citation.ChunkId))
            {
                throw new InvalidOperationException(
                    $"Citation chunk '{citation.ChunkId}' is not in the turn's verified evidence set.");
            }
        }

        var timestamp = nowUtc ?? DateTimeOffset.UtcNow;
        var message = new Message(messageId, Id, "assistant", content, timestamp, citations);
        _messages.Add(message);
        UpdatedAtUtc = timestamp;
        Version++;
        RaiseDomainEvent(new MessageAppended(Id, messageId, "assistant", timestamp));
        return message;
    }
}
