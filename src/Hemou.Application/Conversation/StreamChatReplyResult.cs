using Microsoft.Extensions.AI;

namespace Hemou.Application.Conversation;

public sealed class StreamChatReplyResult
{
    private StreamChatReplyResult(
        bool isCancelled,
        bool isAbstained,
        bool isNotFound,
        string? abstentionMessage,
        Exception? providerException,
        IAsyncEnumerator<ChatResponseUpdate>? updates,
        string? firstToken,
        string modelId,
        Guid? persistedConversationId,
        IReadOnlyList<CitationEventDto> citations,
        IReadOnlyList<ToolCallEventDto> toolCalls,
        IReadOnlyList<ApprovalRequiredEventDto> approvalRequests,
        Func<string, CancellationToken, Task>? persistTurnAsync)
    {
        IsCancelled = isCancelled;
        IsAbstained = isAbstained;
        IsNotFound = isNotFound;
        AbstentionMessage = abstentionMessage;
        ProviderException = providerException;
        Updates = updates;
        FirstToken = firstToken;
        ModelId = modelId;
        PersistedConversationId = persistedConversationId;
        Citations = citations;
        ToolCalls = toolCalls;
        ApprovalRequests = approvalRequests;
        PersistTurnAsync = persistTurnAsync;
    }

    public bool IsCancelled { get; }
    public bool IsAbstained { get; }
    public bool IsNotFound { get; }
    public string? AbstentionMessage { get; }
    public Exception? ProviderException { get; }
    public IAsyncEnumerator<ChatResponseUpdate>? Updates { get; }
    public string? FirstToken { get; }
    public string ModelId { get; }
    public Guid? PersistedConversationId { get; }
    public IReadOnlyList<CitationEventDto> Citations { get; }
    public IReadOnlyList<ToolCallEventDto> ToolCalls { get; }
    public IReadOnlyList<ApprovalRequiredEventDto> ApprovalRequests { get; }
    public Func<string, CancellationToken, Task>? PersistTurnAsync { get; }

    public static StreamChatReplyResult Cancelled() =>
        new(true, false, false, null, null, null, null, string.Empty, null, [], [], [], null);

    public static StreamChatReplyResult NotFound() =>
        new(false, false, true, null, null, null, null, string.Empty, null, [], [], [], null);

    public static StreamChatReplyResult FailedBeforeFirstToken(Exception exception) =>
        new(false, false, false, null, exception, null, null, string.Empty, null, [], [], [], null);

    public static StreamChatReplyResult Abstained(
        string message,
        string modelId,
        Guid? conversationId = null) =>
        new(false, true, false, message, null, null, null, modelId, conversationId, [], [], [], null);

    public static StreamChatReplyResult Started(
        IAsyncEnumerator<ChatResponseUpdate> updates,
        string? firstToken,
        string modelId,
        Guid? conversationId = null,
        IReadOnlyList<CitationEventDto>? citations = null,
        Func<string, CancellationToken, Task>? persistTurnAsync = null,
        IReadOnlyList<ToolCallEventDto>? toolCalls = null,
        IReadOnlyList<ApprovalRequiredEventDto>? approvalRequests = null) =>
        new(false, false, false, null, null, updates, firstToken, modelId, conversationId, citations ?? [], toolCalls ?? [], approvalRequests ?? [], persistTurnAsync);
}
