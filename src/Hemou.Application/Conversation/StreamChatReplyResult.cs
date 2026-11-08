using Microsoft.Extensions.AI;

namespace Hemou.Application.Conversation;

public sealed class StreamChatReplyResult
{
    private StreamChatReplyResult(
        bool isCancelled,
        Exception? providerException,
        IAsyncEnumerator<ChatResponseUpdate>? updates,
        string? firstToken,
        string modelId)
    {
        IsCancelled = isCancelled;
        ProviderException = providerException;
        Updates = updates;
        FirstToken = firstToken;
        ModelId = modelId;
    }

    public bool IsCancelled { get; }
    public Exception? ProviderException { get; }
    public IAsyncEnumerator<ChatResponseUpdate>? Updates { get; }
    public string? FirstToken { get; }
    public string ModelId { get; }

    public static StreamChatReplyResult Cancelled() =>
        new(true, null, null, null, string.Empty);

    public static StreamChatReplyResult FailedBeforeFirstToken(Exception exception) =>
        new(false, exception, null, null, string.Empty);

    public static StreamChatReplyResult Started(
        IAsyncEnumerator<ChatResponseUpdate> updates,
        string? firstToken,
        string modelId) =>
        new(false, null, updates, firstToken, modelId);
}
