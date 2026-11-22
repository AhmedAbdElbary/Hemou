using Hemou.Application.Common;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Mediator;

namespace Hemou.Application.Workflow;

internal static class WorkflowEventPublisher
{
    public static async Task PublishPendingEventsAsync(
        IPublisher publisher,
        ApprovalRequest? approval,
        WorkflowRun? run,
        CancellationToken cancellationToken)
    {
        if (run is not null)
        {
            foreach (var evt in run.DomainEvents.ToArray())
                await publisher.Publish(new DomainEventNotification(evt), cancellationToken);
            run.ClearDomainEvents();
        }

        if (approval is not null)
        {
            foreach (var evt in approval.DomainEvents.ToArray())
                await publisher.Publish(new DomainEventNotification(evt), cancellationToken);
            approval.ClearDomainEvents();
        }
    }

    public static async Task PublishAuditAsync(
        IPublisher publisher,
        ApprovalRequest approval,
        string outcome,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        await publisher.Publish(
            new ApprovalDecisionAudited(
                approval.Id.Value,
                approval.WorkflowRunId.Value,
                approval.ToolName,
                approval.TargetResource,
                outcome,
                approval.RequesterPrincipal.ToString(),
                approval.ApproverPrincipal?.ToString(),
                approval.ExecutorPrincipal?.ToString(),
                approval.PayloadHash,
                occurredAtUtc),
            cancellationToken);
    }
}
