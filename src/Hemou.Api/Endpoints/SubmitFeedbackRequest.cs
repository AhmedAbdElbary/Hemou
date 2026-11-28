namespace Hemou.Api.Endpoints;

public sealed record SubmitFeedbackRequest(
    string Rating,
    string? ReasonTag,
    string? Comment);
