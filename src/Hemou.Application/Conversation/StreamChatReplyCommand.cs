using Hemou.Application.Common;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed record StreamChatReplyCommand(
    string ConversationId,
    string Message,
    string SystemPrompt,
    int MaxMessageLength,
    string ModelId,
    float Temperature,
    IReadOnlyCollection<string>? CallerPrincipals = null,
    string? DocumentType = null,
    string? Source = null,
    bool IncludeSuperseded = false) : ICommand<StreamChatReplyResult>, IValidatableCommand
{
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        if (string.IsNullOrWhiteSpace(Message) || Message.Length > MaxMessageLength)
            return new Dictionary<string, string[]>
            {
                ["message"] = [$"Message must be between 1 and {MaxMessageLength} characters."]
            };

        return new Dictionary<string, string[]>();
    }
}
