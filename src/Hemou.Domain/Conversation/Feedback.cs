namespace Hemou.Domain.Conversation;

public sealed record Feedback
{
    public const int MaxReasonTagLength = 64;
    public const int MaxCommentLength = 500;

    public Feedback(
        string userPrincipal,
        FeedbackRating rating,
        string? reasonTag,
        string? comment,
        DateTimeOffset createdAtUtc)
    {
        if (string.IsNullOrWhiteSpace(userPrincipal))
            throw new ArgumentException("UserPrincipal is required.", nameof(userPrincipal));
        if (!Enum.IsDefined(rating))
            throw new ArgumentOutOfRangeException(nameof(rating), "Invalid feedback rating.");

        var normalizedTag = string.IsNullOrWhiteSpace(reasonTag) ? null : reasonTag.Trim();
        if (normalizedTag is not null && normalizedTag.Length > MaxReasonTagLength)
            throw new ArgumentException($"ReasonTag cannot exceed {MaxReasonTagLength} characters.", nameof(reasonTag));

        var normalizedComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (normalizedComment is not null && normalizedComment.Length > MaxCommentLength)
            throw new ArgumentException($"Comment cannot exceed {MaxCommentLength} characters.", nameof(comment));

        UserPrincipal = userPrincipal.Trim();
        Rating = rating;
        ReasonTag = normalizedTag;
        Comment = normalizedComment;
        CreatedAtUtc = createdAtUtc;
    }

    public string UserPrincipal { get; }
    public FeedbackRating Rating { get; }
    public string? ReasonTag { get; }
    public string? Comment { get; }
    public DateTimeOffset CreatedAtUtc { get; }
}
