using Hemou.Application.Common;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed record DeleteConversationCommand(
    Guid ConversationId,
    IReadOnlyCollection<string> CallerPrincipals)
    : ICommand<Result>, ITransactionalCommand;
