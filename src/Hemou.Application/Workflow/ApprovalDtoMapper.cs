using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;

namespace Hemou.Application.Workflow;

internal static class ApprovalDtoMapper
{
    public static ApprovalDetailDto ToDetailDto(ApprovalRequest request, bool separationOfDutiesEnforced = true) =>
        new(
            request.Id.Value,
            request.WorkflowRunId.Value,
            request.ToolName,
            request.TargetResource,
            request.Diff.TargetVersionETag,
            request.Diff.BeforeStateJson,
            request.Diff.AfterStateJson,
            request.Diff.FinalValidatedArgsJson,
            request.EditedArgsJson,
            request.InvolvedDocumentIds,
            request.Status.ToString(),
            request.RequesterPrincipal.ToString(),
            request.ApproverPrincipal?.ToString(),
            request.ExecutorPrincipal?.ToString(),
            request.IdempotencyKey.Value,
            request.PayloadHash,
            request.ExecutionIntentRecordedAtUtc,
            request.ExpiresAtUtc,
            request.CreatedAtUtc,
            request.DecidedAtUtc,
            request.ExecutedAtUtc,
            request.DecisionNote,
            request.RowVersion,
            separationOfDutiesEnforced);

    public static ApprovalStatusChangedEvent ToStatusChangedEvent(ApprovalRequest request, DateTimeOffset occurredAtUtc) =>
        new(
            $"{request.Id.Value:N}:{request.RowVersion}:{occurredAtUtc.ToUnixTimeMilliseconds()}",
            request.Id.Value,
            request.WorkflowRunId.Value,
            request.ToolName,
            request.TargetResource,
            request.Status.ToString(),
            request.RequesterPrincipal.ToString(),
            request.InvolvedDocumentIds,
            occurredAtUtc);
}
