using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public sealed class NotConfiguredCopilotChatBridge : ICopilotSdkChatBridge
{
    public IAsyncEnumerable<ChatResponseUpdate> StreamChatAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        string? userBearerToken,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException(
            "GitHubCopilot chat provider is selected, but no Copilot SDK bridge is configured in this environment.");
}
