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
    bool IncludeSuperseded = false,
    string? Mode = null,
    IReadOnlyList<string>? Scopes = null) : ICommand<StreamChatReplyResult>, IValidatableCommand
{
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (!string.IsNullOrWhiteSpace(ConversationId) && !Guid.TryParse(ConversationId, out _))
            errors["conversationId"] = ["ConversationId must be empty or a valid GUID."];

        if (string.IsNullOrWhiteSpace(Message) || Message.Length > MaxMessageLength)
            errors["message"] = [$"Message must be between 1 and {MaxMessageLength} characters."];

        if (!string.IsNullOrWhiteSpace(Mode) &&
            !string.Equals(Mode, "docs", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(Mode, "code", StringComparison.OrdinalIgnoreCase))
        {
            errors["mode"] = ["Mode must be 'docs' or 'code'."];
        }

        if (Scopes is not null && Scopes.Any(s => !ChatScopes.IsAllowed(s)))
            errors["scopes"] = [$"Scopes may only contain {string.Join(", ", ChatScopes.Allowed.Select(s => $"'{s}'"))}."];

        return errors;
    }
}
