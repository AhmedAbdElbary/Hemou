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
        var errors = new Dictionary<string, string[]>();

        if (!string.IsNullOrWhiteSpace(ConversationId) && !Guid.TryParse(ConversationId, out _))
            errors["conversationId"] = ["ConversationId must be empty or a valid GUID."];

        if (string.IsNullOrWhiteSpace(Message) || Message.Length > MaxMessageLength)
            errors["message"] = [$"Message must be between 1 and {MaxMessageLength} characters."];

        return errors;
    }
}
