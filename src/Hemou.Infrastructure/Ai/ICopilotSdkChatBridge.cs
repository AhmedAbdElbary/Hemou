using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public interface ICopilotSdkChatBridge
{
    IAsyncEnumerable<ChatResponseUpdate> StreamChatAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        string? userBearerToken,
        CancellationToken cancellationToken = default);
}
