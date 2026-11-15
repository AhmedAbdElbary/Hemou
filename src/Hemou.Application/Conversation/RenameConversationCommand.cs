using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed record RenameConversationCommand(
    Guid ConversationId,
    string Title,
    IReadOnlyCollection<string> CallerPrincipals)
    : ICommand<Result>, ITransactionalCommand, IValidatableCommand
{
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        if (string.IsNullOrWhiteSpace(Title) || Title.Trim().Length > 200)
        {
            return new Dictionary<string, string[]>
            {
                ["title"] = ["Title must be between 1 and 200 characters."]
            };
        }

        return new Dictionary<string, string[]>();
    }
}
