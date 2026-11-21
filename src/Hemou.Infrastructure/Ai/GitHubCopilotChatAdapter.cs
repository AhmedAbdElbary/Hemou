using System.Runtime.CompilerServices;
using Hemou.Application.Identity.Contracts;
using Microsoft.Extensions.AI;

namespace Hemou.Infrastructure.Ai;

public sealed class GitHubCopilotChatAdapter(
    ICopilotSdkChatBridge bridge,
    IUserTokenAccessor userTokenAccessor) : IChatClient
{
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in GetStreamingResponseAsync(messages, options, cancellationToken))
            updates.Add(update);

        return updates.ToChatResponse();
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        // Chat-only seam: built-in Copilot SDK tools are disabled; only caller-provided read-only declarations may be passed.
        var chatOnlyOptions = options is null
            ? new ChatOptions { Tools = null }
            : new ChatOptions
            {
                Temperature = options.Temperature,
                MaxOutputTokens = options.MaxOutputTokens,
                Tools = null
            };

        var userToken = userTokenAccessor.GetAccessToken();
        await foreach (var update in bridge.StreamChatAsync(messages, chatOnlyOptions, userToken, cancellationToken))
            yield return update;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(GitHubCopilotChatAdapter) ? this : null;

    public void Dispose()
    {
    }
}
