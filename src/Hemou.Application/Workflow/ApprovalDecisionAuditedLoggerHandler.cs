using Hemou.Application.Workflow.Contracts;
using Mediator;
using Microsoft.Extensions.Logging;

namespace Hemou.Application.Workflow;

public sealed class ApprovalDecisionAuditedLoggerHandler(ILogger<ApprovalDecisionAuditedLoggerHandler> logger)
    : INotificationHandler<ApprovalDecisionAudited>
{
    public ValueTask Handle(ApprovalDecisionAudited notification, CancellationToken cancellationToken)
    {
        logger.LogInformation(
            "ApprovalDecisionAudited ApprovalId={ApprovalId} WorkflowRunId={WorkflowRunId} Tool={ToolName} Target={TargetResource} Outcome={Outcome} Requester={RequesterPrincipal} Approver={ApproverPrincipal} Executor={ExecutorPrincipal} PayloadHash={PayloadHash} OccurredAtUtc={OccurredAtUtc}",
            notification.ApprovalId,
            notification.WorkflowRunId,
            notification.ToolName,
            notification.TargetResource,
            notification.Outcome,
            notification.RequesterPrincipal,
            notification.ApproverPrincipal,
            notification.ExecutorPrincipal,
            notification.PayloadHash,
            notification.OccurredAtUtc);

        return ValueTask.CompletedTask;
    }
}
