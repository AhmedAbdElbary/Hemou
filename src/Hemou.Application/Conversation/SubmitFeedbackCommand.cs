using Hemou.Application.Common;
using Hemou.Domain.Conversation;
using Hemou.SharedKernel;
using Mediator;

namespace Hemou.Application.Conversation;

public sealed record SubmitFeedbackCommand(
    Guid MessageId,
    string UserPrincipal,
    string Rating,
    string? ReasonTag,
    string? Comment) : ICommand<Result<FeedbackDto>>, ITransactionalCommand, IValidatableCommand
{
    public IReadOnlyDictionary<string, string[]> Validate()
    {
        var errors = new Dictionary<string, string[]>();

        if (MessageId == Guid.Empty)
            errors["messageId"] = ["MessageId is required."];

        if (string.IsNullOrWhiteSpace(UserPrincipal))
            errors["userPrincipal"] = ["UserPrincipal is required."];

        if (!Enum.TryParse<FeedbackRating>(Rating, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            errors["rating"] = ["Rating must be 'ThumbsUp' or 'ThumbsDown'."];

        if (!string.IsNullOrWhiteSpace(ReasonTag) && ReasonTag.Trim().Length > Feedback.MaxReasonTagLength)
            errors["reasonTag"] = [$"ReasonTag cannot exceed {Feedback.MaxReasonTagLength} characters."];

        if (!string.IsNullOrWhiteSpace(Comment) && Comment.Trim().Length > Feedback.MaxCommentLength)
            errors["comment"] = [$"Comment cannot exceed {Feedback.MaxCommentLength} characters."];

        return errors;
    }
}
