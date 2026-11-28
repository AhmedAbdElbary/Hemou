using Hemou.Domain.Conversation;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed class SubmitFeedbackCommandHandler(IConversationRepository conversationRepository)
    : ICommandHandler<SubmitFeedbackCommand, Result<FeedbackDto>>
{
    public async ValueTask<Result<FeedbackDto>> Handle(
        SubmitFeedbackCommand command,
        CancellationToken cancellationToken)
    {
        var conversation = await conversationRepository.GetByMessageIdAsync(command.MessageId, cancellationToken);
        if (conversation is null || !string.Equals(conversation.OwnerPrincipal, command.UserPrincipal, StringComparison.Ordinal))
            return Result.Failure<FeedbackDto>(new DomainError("Conversation.MessageNotFound", "Message was not found."));

        var message = conversation.Messages.FirstOrDefault(m => m.Id == command.MessageId);
        if (message is null)
            return Result.Failure<FeedbackDto>(new DomainError("Conversation.MessageNotFound", "Message was not found."));

        if (!string.Equals(message.Role, "assistant", StringComparison.OrdinalIgnoreCase))
            return Result.Failure<FeedbackDto>(new DomainError("Conversation.InvalidFeedbackTarget", "Feedback can only be submitted on assistant messages."));

        var rating = Enum.Parse<FeedbackRating>(command.Rating, ignoreCase: true);
        var feedback = message.SubmitFeedback(command.UserPrincipal, rating, command.ReasonTag, command.Comment);

        await conversationRepository.UpsertFeedbackAsync(message.Id, feedback, cancellationToken);

        return Result.Success(new FeedbackDto(
            message.Id,
            feedback.Rating.ToString(),
            feedback.ReasonTag,
            feedback.Comment,
            feedback.CreatedAtUtc));
    }
}
