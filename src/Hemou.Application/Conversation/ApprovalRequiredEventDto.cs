namespace Hemou.Application.Conversation;

public sealed record ApprovalRequiredEventDto(
    Guid ApprovalId,
    Guid WorkflowRunId,
    string ToolName,
    string TargetResource,
    string? TargetVersionETag,
    string BeforeStateJson,
    string AfterStateJson,
    DateTimeOffset ExpiresAtUtc,
    string Status);
