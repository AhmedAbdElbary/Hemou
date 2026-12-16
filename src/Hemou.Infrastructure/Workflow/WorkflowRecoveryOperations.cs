using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Workflow;

internal static class WorkflowRecoveryOperations
{
    public static async Task<int> RecoverDispatchPendingAsync(
        IServiceScopeFactory scopeFactory,
        DateTimeOffset now,
        TimeSpan? staleThreshold,
        string pauseReason,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        ApprovalId[] eligibleIds;
        using (var listScope = scopeFactory.CreateScope())
        {
            var listRepo = listScope.ServiceProvider.GetService<IApprovalRequestRepository>();
            if (listRepo is null)
                return 0;

            var pending = await listRepo.ListByStatusAsync(ApprovalStatus.DispatchPending, cancellationToken);
            eligibleIds = pending
                .Where(approval => IsEligibleForRecovery(approval, now, staleThreshold))
                .Select(approval => approval.Id)
                .ToArray();
        }

        if (eligibleIds.Length == 0)
            return 0;

        var recoveredCount = 0;
        foreach (var approvalId in eligibleIds)
        {
            using var itemScope = scopeFactory.CreateScope();
            var repo = itemScope.ServiceProvider.GetService<IApprovalRequestRepository>();
            if (repo is null)
                return recoveredCount;

            var approval = await repo.GetByIdAsync(approvalId, cancellationToken);
            if (approval is null ||
                approval.Status != ApprovalStatus.DispatchPending ||
                !IsEligibleForRecovery(approval, now, staleThreshold))
            {
                continue;
            }

            approval.PauseForReauthorization(pauseReason, now);
            try
            {
                await repo.UpdateAsync(approval, cancellationToken);
            }
            catch (ConcurrencyConflictException ex)
            {
                logger.LogDebug(
                    ex,
                    "Skipped recovering DispatchPending approval {ApprovalId} because it was updated concurrently.",
                    approval.Id.Value);
                continue;
            }

            recoveredCount++;
            var broadcaster = itemScope.ServiceProvider.GetService<IApprovalEventBroadcaster>();
            broadcaster?.Publish(new ApprovalStatusChangedEvent(
                $"{approval.Id.Value:N}:{approval.RowVersion}:{now.ToUnixTimeMilliseconds()}",
                approval.Id.Value,
                approval.WorkflowRunId.Value,
                approval.ToolName,
                approval.TargetResource,
                approval.Status.ToString(),
                approval.RequesterPrincipal.ToString(),
                approval.InvolvedDocumentIds,
                now));
        }

        if (recoveredCount > 0)
        {
            logger.LogInformation(
                "Recovered {Count} DispatchPending approval request(s) to AwaitingReauthorization.",
                recoveredCount);
        }

        return recoveredCount;
    }

    public static async Task<int> FinalizeStrandedExecutedRunsAsync(
        IServiceScopeFactory scopeFactory,
        DateTimeOffset now,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetService<IApprovalRequestRepository>();
        var runRepo = scope.ServiceProvider.GetService<IWorkflowRunRepository>();
        var runner = scope.ServiceProvider.GetService<IWorkflowRunner>();
        if (repo is null || runRepo is null || runner is null)
            return 0;

        var finalizedCount = 0;
        var executed = await repo.ListByStatusAsync(ApprovalStatus.Executed, cancellationToken);
        foreach (var approval in executed)
        {
            var run = await runRepo.GetByIdAsync(approval.WorkflowRunId, cancellationToken);
            if (run is null || run.Status is not (WorkflowStatus.WaitingForApproval or WorkflowStatus.Running))
                continue;

            var finalState = await runner.ResumeAndCompleteAsync(run, "{}", cancellationToken);
            if (run.Status == WorkflowStatus.WaitingForApproval)
                run.Resume(now);

            run.Complete(finalState, now);
            await runRepo.UpdateAsync(run, cancellationToken);
            finalizedCount++;
            logger.LogInformation(
                "Finalized stranded WorkflowRun {WorkflowRunId} for already-executed Approval {ApprovalId}.",
                run.Id.Value,
                approval.Id.Value);
        }

        return finalizedCount;
    }

    private static bool IsEligibleForRecovery(
        ApprovalRequest approval,
        DateTimeOffset now,
        TimeSpan? staleThreshold)
    {
        if (staleThreshold is not { } threshold)
            return true;

        var pendingSince = approval.ExecutionIntentRecordedAtUtc
            ?? approval.DecidedAtUtc
            ?? approval.CreatedAtUtc;

        return pendingSince <= now - threshold;
    }
}
