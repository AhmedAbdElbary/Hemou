using Hemou.Domain.Workflow;
using Hemou.SharedKernel;

namespace Hemou.Application.Workflow;

public interface IWriteToolExecutor
{
    Task<Result<ActionDiff>> BuildDiffAsync(
        string toolName,
        string argumentsJson,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default);

    Task<Result<WriteToolExecutionResult>> ExecuteApprovedAsync(
        ApprovalRequest approvalRequest,
        string resolvedBearerToken,
        CancellationToken cancellationToken = default);
}
