namespace Hemou.Infrastructure.Workflow.Persistence;

internal sealed class ApprovalReadRow
{
    public Guid Id { get; init; }
    public Guid WorkflowRunId { get; init; }
    public string ToolName { get; init; } = string.Empty;
    public string TargetResource { get; init; } = string.Empty;
    public string? TargetVersionETag { get; init; }
    public string BeforeStateJson { get; init; } = "{}";
    public string AfterStateJson { get; init; } = "{}";
    public string FinalValidatedArgsJson { get; init; } = "{}";
    public string? EditedArgsJson { get; init; }
    public Guid[] InvolvedDocumentIds { get; init; } = [];
    public string Status { get; init; } = string.Empty;
    public string RequesterPrincipal { get; init; } = string.Empty;
    public string? ApproverPrincipal { get; init; }
    public string? ExecutorPrincipal { get; init; }
    public string IdempotencyKey { get; init; } = string.Empty;
    public string PayloadHash { get; init; } = string.Empty;
    public DateTimeOffset? ExecutionIntentRecordedAtUtc { get; init; }
    public DateTimeOffset ExpiresAtUtc { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? DecidedAtUtc { get; init; }
    public DateTimeOffset? ExecutedAtUtc { get; init; }
    public string? DecisionNote { get; init; }
    public int RowVersion { get; init; }
}
