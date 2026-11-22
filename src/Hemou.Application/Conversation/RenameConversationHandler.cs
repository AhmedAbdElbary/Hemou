using Hemou.Domain.Conversation;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed class RenameConversationHandler(IConversationRepository repository)
    : ICommandHandler<RenameConversationCommand, Result>
{
    public async ValueTask<Result> Handle(
        RenameConversationCommand command,
        CancellationToken cancellationToken)
    {
        var owner = command.CallerPrincipals.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
        if (string.IsNullOrWhiteSpace(owner))
            return Result.Failure(new DomainError("Conversation.NotFound", "Conversation was not found."));

        var conversation = await repository.GetAsync(command.ConversationId, cancellationToken);
        if (conversation is null || !string.Equals(conversation.OwnerPrincipal, owner, StringComparison.Ordinal))
            return Result.Failure(new DomainError("Conversation.NotFound", "Conversation was not found."));

        conversation.Rename(owner, command.Title);
        return Result.Success();
    }
}
