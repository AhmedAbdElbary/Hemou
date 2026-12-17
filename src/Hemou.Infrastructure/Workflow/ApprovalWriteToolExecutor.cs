using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Infrastructure.Workflow;

public sealed class ApprovalWriteToolExecutor(
    CreateChangeRequestTool createChangeRequestTool,
    UpdateWorkOrderTool updateWorkOrderTool) : IWriteToolExecutor
{
    public async Task<Result<ActionDiff>> BuildDiffAsync(
        string toolName,
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        if (string.Equals(toolName, createChangeRequestTool.ToolName, StringComparison.OrdinalIgnoreCase))
            return await createChangeRequestTool.BuildDiffAsync(argumentsJson, resolvedBearerToken, cancellationToken);

        if (string.Equals(toolName, updateWorkOrderTool.ToolName, StringComparison.OrdinalIgnoreCase))
            return await updateWorkOrderTool.BuildDiffAsync(argumentsJson, resolvedBearerToken, cancellationToken);

        return Result.Failure<ActionDiff>(new DomainError(
            "workflow.unknown_write_tool",
            $"No write tool executor registered for '{toolName}'."));
    }

    public async Task<Result<WriteToolExecutionResult>> ExecuteApprovedAsync(
        ApprovalRequest approvalRequest,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approvalRequest);

        if (approvalRequest.Status != ApprovalStatus.DispatchPending)
        {
            return Result.Failure<WriteToolExecutionResult>(new DomainError(
                "workflow.approval_not_dispatch_pending",
                $"Write tool execution requires ApprovalStatus.DispatchPending, but status was '{approvalRequest.Status}'."));
        }

        var argsJson = approvalRequest.Diff.FinalValidatedArgsJson;
        var idempotencyKey = approvalRequest.IdempotencyKey.Value;
        var expectedETag = approvalRequest.Diff.TargetVersionETag;

        Result<MockInternalApiResponse> apiResult;
        if (string.Equals(approvalRequest.ToolName, createChangeRequestTool.ToolName, StringComparison.OrdinalIgnoreCase))
        {
            apiResult = await createChangeRequestTool.DispatchAsync(
                argsJson,
                idempotencyKey,
                expectedETag,
                resolvedBearerToken,
                cancellationToken);
        }
        else if (string.Equals(approvalRequest.ToolName, updateWorkOrderTool.ToolName, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(expectedETag))
            {
                return Result.Failure<WriteToolExecutionResult>(new DomainError(
                    "workflow.missing_etag",
                    "Target version ETag is required for work order updates."));
            }

            apiResult = await updateWorkOrderTool.DispatchAsync(
                argsJson,
                idempotencyKey,
                expectedETag,
                resolvedBearerToken,
                cancellationToken);
        }
        else
        {
            return Result.Failure<WriteToolExecutionResult>(new DomainError(
                "workflow.unknown_write_tool",
                $"No write tool executor registered for '{approvalRequest.ToolName}'."));
        }

        if (apiResult.IsFailure)
            return Result.Failure<WriteToolExecutionResult>(apiResult.Error);

        return Result.Success(new WriteToolExecutionResult(
            apiResult.Value.Body,
            apiResult.Value.ETag,
            IsTransientOrUnknownOutcome: false,
            IsPreconditionFailed: false,
            StatusCode: 200));
    }
}
