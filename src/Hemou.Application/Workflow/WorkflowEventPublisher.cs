using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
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
        CancellationToken cancellationToken,
        IIntegrationEventOutbox? outbox = null)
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

        if (outbox is not null)
        {
            var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D");
            var actor = approval.ExecutorPrincipal?.ToString()
                ?? approval.ApproverPrincipal?.ToString()
                ?? approval.RequesterPrincipal.ToString();

            await outbox.PersistImmediateAsync(
                new ApprovalDecisionAuditedV1(
                    Guid.NewGuid(),
                    occurredAtUtc,
                    correlationId,
                    actor,
                    approval.Id.Value,
                    approval.WorkflowRunId.Value,
                    approval.ToolName,
                    approval.TargetResource,
                    outcome,
                    approval.RequesterPrincipal.ToString(),
                    approval.ApproverPrincipal?.ToString(),
                    approval.ExecutorPrincipal?.ToString(),
                    approval.PayloadHash),
                cancellationToken);

            if (outcome is "Executed" or "Failed")
            {
                await outbox.PersistImmediateAsync(
                    new WriteToolExecutedV1(
                        Guid.NewGuid(),
                        occurredAtUtc,
                        correlationId,
                        actor,
                        approval.WorkflowRunId.Value,
                        approval.Id.Value,
                        approval.ToolName,
                        approval.TargetResource,
                        outcome,
                        approval.PayloadHash),
                    cancellationToken);
            }
        }
    }
}
