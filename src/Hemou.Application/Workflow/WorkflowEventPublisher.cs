using System.Diagnostics;
using Hemou.Application.Audit.Contracts;
using Hemou.Application.Common;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Mediator;

namespace Hemou.Application.Workflow;

public static class WorkflowEventPublisher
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

    public static void EnqueueAudit(
        IIntegrationEventOutbox? outbox,
        ApprovalRequest approval,
        string outcome,
        DateTimeOffset occurredAtUtc,
        string? actorPrincipalOverride = null)
    {
        if (outbox is null)
            return;

        var correlationId = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("D");
        var actor = !string.IsNullOrWhiteSpace(actorPrincipalOverride)
            ? actorPrincipalOverride
            : approval.ExecutorPrincipal?.ToString()
              ?? approval.ApproverPrincipal?.ToString()
              ?? approval.RequesterPrincipal.ToString();

        outbox.Enqueue(new ApprovalDecisionAuditedV1(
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
            approval.ApproverPrincipal?.ToString() ?? actorPrincipalOverride,
            approval.ExecutorPrincipal?.ToString(),
            approval.PayloadHash));

        if (outcome is "Executed" or "Failed")
        {
            outbox.Enqueue(new WriteToolExecutedV1(
                Guid.NewGuid(),
                occurredAtUtc,
                correlationId,
                actor,
                approval.WorkflowRunId.Value,
                approval.Id.Value,
                approval.ToolName,
                approval.TargetResource,
                outcome,
                approval.PayloadHash));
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
