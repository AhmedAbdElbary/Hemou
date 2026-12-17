using Hemou.Domain.Conversation;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed class DeleteConversationHandler(IConversationRepository repository)
    : ICommandHandler<DeleteConversationCommand, Result>
{
    public async ValueTask<Result> Handle(
        DeleteConversationCommand command,
        CancellationToken cancellationToken)
    {
        var owner = command.CallerPrincipals.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p));
        if (string.IsNullOrWhiteSpace(owner))
            return Result.Failure(new DomainError("Conversation.NotFound", "Conversation was not found."));

        var conversation = await repository.GetAsync(command.ConversationId, cancellationToken);
        if (conversation is null || !string.Equals(conversation.OwnerPrincipal, owner, StringComparison.Ordinal))
            return Result.Failure(new DomainError("Conversation.NotFound", "Conversation was not found."));

        conversation.EnsureCanDelete(owner);
        repository.Remove(conversation);
        return Result.Success();
    }
}
