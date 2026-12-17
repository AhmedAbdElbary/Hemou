using Hemou.Application.Common;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Hemou.Infrastructure.Backplane;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hemou.Infrastructure.Workflow;

internal static class WorkflowRecoveryOperations
{
    private const int StrandedRunBatchSize = 50;

    public static async Task<int> RecoverDispatchPendingAsync(
        IServiceScopeFactory scopeFactory,
        DateTimeOffset now,
        TimeSpan? staleThreshold,
        string pauseReason,
        ILogger logger,
        CancellationToken cancellationToken,
        TimeProvider? timeProvider = null)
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

            var leaseProvider = itemScope.ServiceProvider.GetService<IApprovalDispatchLeaseProvider>();
            IApprovalDispatchLease? acquiredLease = null;
            if (leaseProvider is not null)
            {
                var leaseResult = await leaseProvider.TryAcquireAsync(approvalId, cancellationToken);
                if (leaseResult.Status == ApprovalDispatchLeaseStatus.CapacityExhausted)
                {
                    logger.LogWarning(
                        "Stopping DispatchPending recovery pass early at approval {ApprovalId} because host dispatch lease capacity is exhausted; remaining candidates will be retried on the next sweep.",
                        approvalId.Value);
                    break;
                }

                if (!leaseResult.IsAcquired)
                {
                    logger.LogDebug(
                        "Skipped recovering DispatchPending approval {ApprovalId} because lease was not acquired ({Status}).",
                        approvalId.Value,
                        leaseResult.Status);
                    continue;
                }

                acquiredLease = leaseResult.Lease;
            }

            await using var lease = acquiredLease;

            using var itemCts = lease is null
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lease.LeaseLostToken);
            var itemCt = itemCts.Token;

            try
            {
                if (lease is not null &&
                    (lease.LeaseLostToken.IsCancellationRequested || !await lease.VerifyStillHeldAsync(itemCt)))
                {
                    logger.LogWarning(
                        "Skipped recovering DispatchPending approval {ApprovalId} because dispatch lease ownership was lost.",
                        approvalId.Value);
                    continue;
                }

                var transitionNow = timeProvider?.GetUtcNow() ?? DateTimeOffset.UtcNow;
                var approval = await repo.GetByIdAsync(approvalId, itemCt);
                if (approval is null ||
                    approval.Status != ApprovalStatus.DispatchPending ||
                    !IsEligibleForRecovery(approval, transitionNow, staleThreshold))
                {
                    continue;
                }

                var unitOfWork = itemScope.ServiceProvider.GetService<IUnitOfWork>();
                var backplaneNotifier = itemScope.ServiceProvider.GetService<IPostgresBackplaneNotifier>();
                var backplaneInstanceId = itemScope.ServiceProvider.GetService<BackplaneInstanceId>();
                var payload = backplaneInstanceId is null
                    ? approval.Id.Value.ToString("D")
                    : $"{approval.Id.Value:D}|{backplaneInstanceId.Value}";

                if (unitOfWork is null &&
                    lease is not null &&
                    (lease.LeaseLostToken.IsCancellationRequested || !await lease.VerifyStillHeldAsync(itemCt)))
                {
                    logger.LogWarning(
                        "Skipped recovering DispatchPending approval {ApprovalId} because dispatch lease ownership was lost before update.",
                        approval.Id.Value);
                    continue;
                }

                approval.PauseForReauthorization(pauseReason, transitionNow);
                try
                {
                    if (unitOfWork is not null)
                    {
                        await unitOfWork.BeginAsync(itemCt);
                        try
                        {
                            await repo.UpdateAsync(approval, itemCt);
                            if (backplaneNotifier is not null)
                            {
                                await backplaneNotifier.NotifyAsync(
                                    PostgresBackplaneChannels.ApprovalEvents,
                                    payload,
                                    itemCt);
                            }

                            if (lease is not null &&
                                (lease.LeaseLostToken.IsCancellationRequested || !await lease.VerifyStillHeldAsync(itemCt)))
                            {
                                logger.LogWarning(
                                    "Rolling back recovery of DispatchPending approval {ApprovalId} because dispatch lease ownership was lost before commit.",
                                    approval.Id.Value);
                                await unitOfWork.RollbackAsync(CancellationToken.None);
                                continue;
                            }

                            await unitOfWork.CommitAsync(itemCt);
                        }
                        catch
                        {
                            await unitOfWork.RollbackAsync(CancellationToken.None);
                            throw;
                        }
                    }
                    else
                    {
                        await repo.UpdateAsync(approval, itemCt);
                        if (backplaneNotifier is not null)
                        {
                            await backplaneNotifier.NotifyAsync(
                                PostgresBackplaneChannels.ApprovalEvents,
                                payload,
                                itemCt);
                        }
                    }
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
                    $"{approval.Id.Value:N}:{approval.RowVersion}",
                    approval.Id.Value,
                    approval.WorkflowRunId.Value,
                    approval.ToolName,
                    approval.TargetResource,
                    approval.Status.ToString(),
                    approval.RequesterPrincipal.ToString(),
                    approval.InvolvedDocumentIds,
                    transitionNow));
            }
            catch (OperationCanceledException) when (lease is { LeaseLostToken.IsCancellationRequested: true } && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(
                    "Aborted recovering DispatchPending approval {ApprovalId} because its dispatch lease was lost.",
                    approvalId.Value);
            }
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
        var finalizedCount = 0;
        var attemptedRunIds = new HashSet<WorkflowRunId>();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            WorkflowRunId[] batchIds;
            using (var listScope = scopeFactory.CreateScope())
            {
                var listRepo = listScope.ServiceProvider.GetService<IWorkflowRunRepository>();
                var listRunner = listScope.ServiceProvider.GetService<IWorkflowRunner>();
                if (listRepo is null || listRunner is null)
                    return finalizedCount;

                var strandedRunIds = await listRepo.ListStrandedRunIdsForExecutedApprovalsAsync(
                    StrandedRunBatchSize,
                    attemptedRunIds,
                    cancellationToken);
                if (strandedRunIds.Count == 0)
                    return finalizedCount;

                batchIds = strandedRunIds.ToArray();
            }

            foreach (var runId in batchIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attemptedRunIds.Add(runId);

                using var itemScope = scopeFactory.CreateScope();
                var runRepo = itemScope.ServiceProvider.GetService<IWorkflowRunRepository>();
                var runner = itemScope.ServiceProvider.GetService<IWorkflowRunner>();
                if (runRepo is null || runner is null)
                    return finalizedCount;

                try
                {
                    var run = await runRepo.GetByIdAsync(runId, cancellationToken);
                    if (run is null || run.Status is not (WorkflowStatus.WaitingForApproval or WorkflowStatus.Running))
                        continue;

                    var finalState = await runner.ResumeAndCompleteAsync(run, "{}", cancellationToken);
                    if (run.Status == WorkflowStatus.WaitingForApproval)
                        run.Resume(now);

                    run.Complete(finalState, now);
                    await runRepo.UpdateAsync(run, cancellationToken);
                    finalizedCount++;
                    logger.LogInformation(
                        "Finalized stranded WorkflowRun {WorkflowRunId} for an already-executed approval.",
                        run.Id.Value);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (ConcurrencyConflictException ex)
                {
                    logger.LogDebug(
                        ex,
                        "Skipped finalizing stranded WorkflowRun {WorkflowRunId} because it was updated concurrently.",
                        runId.Value);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(
                        ex,
                        "Failed to finalize stranded WorkflowRun {WorkflowRunId}; advancing past it for this recovery pass.",
                        runId.Value);
                }
            }

            if (batchIds.Length < StrandedRunBatchSize)
                return finalizedCount;
        }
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
