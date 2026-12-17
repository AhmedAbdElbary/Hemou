using Hemou.Application.Workflow.Contracts;

namespace Hemou.Application.Workflow;

public interface IApprovalReadStore
{
    Task<IReadOnlyList<ApprovalSummaryDto>> ListApprovalsAsync(
        string callerSubject,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);

    Task<ApprovalDetailDto?> GetApprovalDetailAsync(
        Guid approvalId,
        string callerSubject,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);

    Task<WorkflowRunDto?> GetWorkflowRunAsync(
        Guid workflowRunId,
        string callerSubject,
        bool isApprover,
        IReadOnlyCollection<string> callerScopes,
        IReadOnlyCollection<string> callerPrincipals,
        CancellationToken cancellationToken = default);
}
