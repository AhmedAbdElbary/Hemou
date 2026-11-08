using Mediator;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Conversation;

public sealed class StreamChatReplyHandler(
    IChatClient chatClient,
    ILogger<StreamChatReplyHandler> logger)
    : ICommandHandler<StreamChatReplyCommand, StreamChatReplyResult>
{
    public async ValueTask<StreamChatReplyResult> Handle(
        StreamChatReplyCommand command,
        CancellationToken cancellationToken)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, command.SystemPrompt),
            new(ChatRole.User, command.Message)
        ];

        var options = new ChatOptions { Temperature = command.Temperature };
        var updates = chatClient.GetStreamingResponseAsync(messages, options, cancellationToken)
            .GetAsyncEnumerator(cancellationToken);

        // Pull until the first token so provider failures can still be reported as a 503 before SSE headers are sent.
        string? firstToken = null;
        try
        {
            while (firstToken is null && await updates.MoveNextAsync())
            {
                if (!string.IsNullOrEmpty(updates.Current.Text))
                    firstToken = updates.Current.Text;
            }
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            await updates.DisposeAsync();
            return StreamChatReplyResult.Cancelled();
        }
        catch (Exception ex)
        {
            await updates.DisposeAsync();
            logger.LogError(ex, "AI provider failed before the first token was streamed.");
            return StreamChatReplyResult.FailedBeforeFirstToken(ex, command.ProviderEndpoint);
        }

        return StreamChatReplyResult.Started(updates, firstToken, command.ModelId);
    }
}
