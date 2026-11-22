namespace Hemou.Application.Workflow;

public sealed record WriteToolExecutionResult(
    string ResponseJson,
    string? ETag,
    bool IsTransientOrUnknownOutcome,
    bool IsPreconditionFailed,
    int? StatusCode);
