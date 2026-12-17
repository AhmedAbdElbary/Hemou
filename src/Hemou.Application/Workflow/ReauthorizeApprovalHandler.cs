using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Application.Workflow;

public sealed class ReauthorizeApprovalHandler(
    IApprovalRequestRepository approvalRequestRepository,
    IWorkflowRunRepository workflowRunRepository,
    IToolRegistry toolRegistry,
    IToolsSettingsProvider toolsSettingsProvider,
    IWorkflowsSettingsProvider workflowsSettingsProvider,
    IUserTokenExchangeStrategy tokenExchangeStrategy,
    IWriteToolExecutor writeToolExecutor,
    IWorkflowRunner workflowRunner,
    IDocumentAclChecker documentAclChecker,
    ITokenLifetimeInspector tokenLifetimeInspector,
    ICurrentUserAccessor currentUserAccessor,
    IUserTokenAccessor userTokenAccessor,
    IUnitOfWork unitOfWork,
    IPublisher publisher,
    IApprovalEventBroadcaster broadcaster,
    TimeProvider? timeProvider = null,
    IIntegrationEventOutbox? outbox = null,
    IApprovalDispatchLeaseProvider? dispatchLeaseProvider = null,
    IServiceScopeFactory? scopeFactory = null)
    : ICommandHandler<ReauthorizeApprovalCommand, Result<DecideApprovalOutcomeDto>>
{
    private TimeProvider Clock => timeProvider ?? TimeProvider.System;
    public async ValueTask<Result<DecideApprovalOutcomeDto>> Handle(
        ReauthorizeApprovalCommand command,
        CancellationToken cancellationToken)
    {
        var user = currentUserAccessor.GetCurrentCallerIdentity();
        if (user is null)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.unauthorized",
                "Authenticated user is required."));
        }

        var isApprover = user.Roles.Any(r =>
            string.Equals(r, "Approver", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase));
        if (!isApprover)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.forbidden",
                "Approver role is required to reauthorize approval requests."));
        }

        var approval = await approvalRequestRepository.GetByIdAsync(ApprovalId.From(command.ApprovalId), cancellationToken);
        if (approval is null)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.approval_not_found",
                "Approval request was not found."));
        }

        var definition = toolRegistry.Get(approval.ToolName);
        if (definition is null)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.unknown_tool",
                $"Tool '{approval.ToolName}' is not registered."));
        }

        var userToken = userTokenAccessor.GetAccessToken();
        if (string.IsNullOrWhiteSpace(userToken))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.missing_user_token",
                "User bearer token is required."));
        }

        var tokenScopes = JwtScopeReader.ExtractScopes(userToken);
        if (!definition.RequiredScopes.All(s => tokenScopes.Contains(s)))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.forbidden",
                $"Caller lacks required tool scope(s): {string.Join(", ", definition.RequiredScopes)}."));
        }

        var callerPrincipals = user.Principals;

        if (!await documentAclChecker.HasAccessToAllAsync(approval.InvolvedDocumentIds, callerPrincipals, cancellationToken))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.forbidden",
                "Caller lacks ACL access to one or more involved documents."));
        }

        var wfSettings = workflowsSettingsProvider.GetSettings();
        if (command.ExpectedRowVersion != approval.RowVersion ||
            !string.Equals(command.ExpectedPayloadHash, approval.PayloadHash, StringComparison.Ordinal))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.stale_confirmation",
                "Approval request was modified since it was reviewed. Refresh and confirm the updated diff."));
        }
        var remainingLifetime = tokenLifetimeInspector.GetRemainingLifetime(userToken);
        if (remainingLifetime.HasValue &&
            remainingLifetime.Value < TimeSpan.FromSeconds(wfSettings.MinRemainingTokenLifetimeSeconds))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.reauthorization_required",
                "Approver token remaining lifetime is below the minimum threshold."));
        }

        var approverPrincipal = new Principal(PrincipalKind.User, user.Subject);
        var now = Clock.GetUtcNow();
        var expectedRowVersion = approval.RowVersion;

        try
        {
            approval.ResumeFromReauthorization(approverPrincipal, wfSettings.EnforceSeparationOfDuties, now);
        }
        catch (InvalidOperationException ex)
        {
            if (now >= approval.ExpiresAtUtc &&
                approval.Status == ApprovalStatus.AwaitingReauthorization &&
                approval.DispatchAttemptedAtUtc is null)
            {
                approval.MarkExpired(now);
                await PersistStateAndEnqueueAuditAsync(approval, null, "Expired", now, CancellationToken.None, approverPrincipal.ToString());
                await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
                await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Expired", now, CancellationToken.None);
                broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.approval_expired",
                    "Approval request expired before first dispatch."));
            }

            var code = wfSettings.EnforceSeparationOfDuties && approverPrincipal == approval.RequesterPrincipal
                ? "workflow.separation_of_duties_violation"
                : "workflow.invalid_state";
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(code, ex.Message));
        }

        IApprovalDispatchLease? dispatchLease = null;
        if (dispatchLeaseProvider is not null)
        {
            var leaseResult = await dispatchLeaseProvider.TryAcquireAsync(approval.Id, cancellationToken);
            if (leaseResult.Status == ApprovalDispatchLeaseStatus.CapacityExhausted)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.dispatch_capacity_exhausted",
                    "Approval dispatch capacity is temporarily exhausted. Retry shortly."));
            }

            if (!leaseResult.IsAcquired)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.dispatch_in_progress",
                    "Approval request is already being dispatched concurrently."));
            }

            dispatchLease = leaseResult.Lease;
        }

        await using var ownedLease = dispatchLease;
        if (ownedLease is not null &&
            (ownedLease.LeaseLostToken.IsCancellationRequested ||
             !await ownedLease.VerifyStillHeldAsync(cancellationToken)))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.dispatch_lease_lost",
                "Approval dispatch lease was lost before execution could begin. Retry shortly."));
        }

        var claimed = await approvalRequestRepository.TryClaimAsync(approval, expectedRowVersion, cancellationToken);
        if (!claimed)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.concurrent_claim_conflict",
                "Approval request was modified concurrently."));
        }

        var toolsSettings = toolsSettingsProvider.GetSettings();
        var resolvedTokenResult = await tokenExchangeStrategy.ResolveTokenAsync(
            userToken,
            toolsSettings.TargetAudience,
            cancellationToken);
        if (resolvedTokenResult.IsFailure)
        {
            approval.PauseForReauthorization(resolvedTokenResult.Error.Message, DateTimeOffset.UtcNow);
            await approvalRequestRepository.UpdateAsync(approval, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, DateTimeOffset.UtcNow));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval),
                ReauthorizationRequired: true));
        }

        var resolvedToken = resolvedTokenResult.Value;
        var resolvedScopes = JwtScopeReader.ExtractScopes(resolvedToken);
        var resolvedLifetime = tokenLifetimeInspector.GetRemainingLifetime(resolvedToken);
        if (!definition.RequiredScopes.All(s => resolvedScopes.Contains(s)) ||
            !resolvedLifetime.HasValue ||
            resolvedLifetime.Value < TimeSpan.FromSeconds(wfSettings.MinRemainingTokenLifetimeSeconds))
        {
            var checkNow = DateTimeOffset.UtcNow;
            approval.PauseForReauthorization(
                "Resolved dispatch token lacks required scopes, exp claim, or minimum remaining lifetime.",
                checkNow);
            await PersistStateAndEnqueueAuditAsync(approval, null, "AwaitingReauthorization", checkNow, CancellationToken.None, approverPrincipal.ToString());
            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "AwaitingReauthorization", checkNow, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, checkNow));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ReauthorizationRequired: true));
        }

        var dispatchNow = Clock.GetUtcNow();
        if (approval.DispatchAttemptedAtUtc is null && dispatchNow >= approval.ExpiresAtUtc)
        {
            approval.MarkExpired(dispatchNow);
            await PersistStateAndEnqueueAuditAsync(approval, null, "Expired", dispatchNow, CancellationToken.None, approverPrincipal.ToString());
            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Expired", dispatchNow, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, dispatchNow));
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.approval_expired",
                "Approval request expired before first dispatch."));
        }

        if (ownedLease is not null &&
            (ownedLease.LeaseLostToken.IsCancellationRequested ||
             !await ownedLease.VerifyStillHeldAsync(CancellationToken.None)))
        {
            return await PauseForReauthorizationHandlingRaceAsync(
                approval,
                wfSettings,
                approverPrincipal,
                "Approval dispatch lease was lost before upstream execution; reauthorization required.",
                dispatchNow);
        }

        approval.MarkDispatchAttempted(dispatchNow);
        try
        {
            await approvalRequestRepository.UpdateAsync(approval, CancellationToken.None);
        }
        catch (ConcurrencyConflictException) when (ownedLease is { LeaseLostToken.IsCancellationRequested: true })
        {
            return await ReturnExistingPausedApprovalAsync(approval, wfSettings);
        }

        Result<WriteToolExecutionResult> execResult;
        // ADR-0009: post-claim dispatch stays independent of client disconnects; only lease loss cancels in-flight dispatch.
        var dispatchToken = ownedLease?.LeaseLostToken ?? CancellationToken.None;
        try
        {
            execResult = await writeToolExecutor.ExecuteApprovedAsync(approval, resolvedToken, dispatchToken);
        }
        catch (OperationCanceledException)
        {
            var reason = ownedLease is { LeaseLostToken.IsCancellationRequested: true }
                ? "Approval dispatch lease was lost during execution; dispatch was cancelled and reauthorization is required."
                : "Write tool dispatch was cancelled or timed out; reauthorization required.";
            execResult = Result.Failure<WriteToolExecutionResult>(new DomainError("workflow.timeout", reason));
        }

        var execNow = DateTimeOffset.UtcNow;
        var originalExecutionIntentRecordedAtUtc = approval.ExecutionIntentRecordedAtUtc;

        if (execResult.IsSuccess)
        {
            var run = await workflowRunRepository.GetByIdAsync(approval.WorkflowRunId, CancellationToken.None);
            if (run is not null && run.Status is not (WorkflowStatus.WaitingForApproval or WorkflowStatus.Running))
            {
                return await ReconcileSuccessfulWriteInFreshScopeAsync(
                    approval.Id,
                    wfSettings,
                    approverPrincipal,
                    originalExecutionIntentRecordedAtUtc,
                    ownedLease,
                    execResult.Value.ResponseJson,
                    execNow);
            }

            SerializedAgentState? finalState = null;
            if (run is not null)
                finalState = await workflowRunner.ResumeAndCompleteAsync(run, execResult.Value.ResponseJson, CancellationToken.None);

            await unitOfWork.BeginAsync(CancellationToken.None);
            try
            {
                approval.MarkExecuted(approverPrincipal, execNow);
                if (run is not null)
                {
                    if (run.Status == WorkflowStatus.WaitingForApproval)
                        run.Resume(execNow);

                    run.Complete(finalState, execNow);
                }

                await approvalRequestRepository.UpdateAsync(approval, CancellationToken.None);
                if (run is not null)
                    await workflowRunRepository.UpdateAsync(run, CancellationToken.None);

                await unitOfWork.SaveChangesAsync(CancellationToken.None);
                WorkflowEventPublisher.EnqueueAudit(outbox, approval, "Executed", execNow, approverPrincipal.ToString());
                await unitOfWork.CommitAsync(CancellationToken.None);
            }
            catch (ConcurrencyConflictException)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return await ReconcileSuccessfulWriteInFreshScopeAsync(
                    approval.Id,
                    wfSettings,
                    approverPrincipal,
                    originalExecutionIntentRecordedAtUtc,
                    ownedLease,
                    execResult.Value.ResponseJson,
                    execNow);
            }
            catch
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                throw;
            }

            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, run, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Executed", execNow, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, execNow));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ExecutionResponseJson: execResult.Value.ResponseJson));
        }

        if (execResult.Error.Code == "workflow.upstream_precondition_failed")
        {
            var freshDiffResult = await writeToolExecutor.BuildDiffAsync(
                approval.ToolName,
                approval.Diff.FinalValidatedArgsJson,
                resolvedToken,
                CancellationToken.None);
            if (freshDiffResult.IsSuccess)
            {
                var freshHash = PayloadHasher.ComputeSha256Hex(
                    approval.ToolName,
                    approval.TargetResource,
                    freshDiffResult.Value.FinalValidatedArgsJson);
                approval.RequireReconfirmation(
                    freshDiffResult.Value,
                    freshHash,
                    "Upstream precondition failed (412); target changed before execution.",
                    null,
                    execNow);
                await PersistStateAndEnqueueAuditAsync(approval, null, "ReconfirmationRequired", execNow, CancellationToken.None, approverPrincipal.ToString());
                await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
                await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "ReconfirmationRequired", execNow, CancellationToken.None);
                broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, execNow));
                return Result.Success(new DecideApprovalOutcomeDto(
                    ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                    ReconfirmationRequired: true));
            }

            approval.PauseForReauthorization(
                $"Precondition failed (412) and diff refresh failed ({freshDiffResult.Error.Message}); reauthorization required.",
                execNow);
            await PersistStateAndEnqueueAuditAsync(approval, null, "AwaitingReauthorization", execNow, CancellationToken.None, approverPrincipal.ToString());
            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "AwaitingReauthorization", execNow, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, execNow));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ReauthorizationRequired: true));
        }

        if (execResult.Error.Code is "workflow.upstream_unauthorized" or "workflow.upstream_error" or "workflow.timeout")
        {
            return await PauseForReauthorizationHandlingRaceAsync(
                approval,
                wfSettings,
                approverPrincipal,
                execResult.Error.Message,
                execNow);
        }

        var failedRun = await workflowRunRepository.GetByIdAsync(approval.WorkflowRunId, CancellationToken.None);
        await unitOfWork.BeginAsync(CancellationToken.None);
        try
        {
            approval.MarkFailed(execResult.Error.Message, execNow);
            if (failedRun is not null && failedRun.Status is WorkflowStatus.Running or WorkflowStatus.WaitingForApproval)
                failedRun.Fail(execNow);

            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            WorkflowEventPublisher.EnqueueAudit(outbox, approval, "Failed", execNow, approverPrincipal.ToString());
            await unitOfWork.CommitAsync(CancellationToken.None);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }

        await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, failedRun, CancellationToken.None);
        await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Failed", execNow, CancellationToken.None);
        broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, execNow));
        return Result.Failure<DecideApprovalOutcomeDto>(execResult.Error);
    }

    private async Task PersistStateAndEnqueueAuditAsync(
        ApprovalRequest approval,
        WorkflowRun? run,
        string outcome,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken,
        string? actorPrincipalOverride = null)
    {
        await unitOfWork.BeginAsync(cancellationToken);
        try
        {
            await approvalRequestRepository.UpdateAsync(approval, cancellationToken);
            if (run is not null)
                await workflowRunRepository.UpdateAsync(run, cancellationToken);

            WorkflowEventPublisher.EnqueueAudit(outbox, approval, outcome, occurredAtUtc, actorPrincipalOverride);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            await unitOfWork.CommitAsync(cancellationToken);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<Result<DecideApprovalOutcomeDto>> PauseForReauthorizationHandlingRaceAsync(
        ApprovalRequest approval,
        WorkflowsSettings wfSettings,
        Principal approverPrincipal,
        string reason,
        DateTimeOffset occurredAtUtc)
    {
        approval.PauseForReauthorization(reason, occurredAtUtc);
        try
        {
            await PersistStateAndEnqueueAuditAsync(
                approval,
                null,
                "AwaitingReauthorization",
                occurredAtUtc,
                CancellationToken.None,
                approverPrincipal.ToString());
        }
        catch (ConcurrencyConflictException)
        {
            return await ReturnExistingPausedApprovalAsync(approval, wfSettings);
        }

        await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
        await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "AwaitingReauthorization", occurredAtUtc, CancellationToken.None);
        broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, occurredAtUtc));
        return Result.Success(new DecideApprovalOutcomeDto(
            ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
            ReauthorizationRequired: true));
    }

    private async Task<Result<DecideApprovalOutcomeDto>> ReturnExistingPausedApprovalAsync(
        ApprovalRequest fallbackApproval,
        WorkflowsSettings wfSettings)
    {
        ApprovalRequest? latest;
        if (scopeFactory is not null)
        {
            using var freshScope = scopeFactory.CreateScope();
            var freshRepo = freshScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
            latest = await freshRepo.GetByIdAsync(fallbackApproval.Id, CancellationToken.None);
        }
        else
        {
            latest = await approvalRequestRepository.GetByIdAsync(fallbackApproval.Id, CancellationToken.None);
        }

        if (latest is { Status: ApprovalStatus.AwaitingReauthorization })
        {
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(latest, wfSettings.EnforceSeparationOfDuties),
                ReauthorizationRequired: true));
        }

        if (latest is { Status: ApprovalStatus.Executed })
        {
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(latest, wfSettings.EnforceSeparationOfDuties)));
        }

        return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
            "workflow.concurrent_claim_conflict",
            "Approval request was modified concurrently while pausing for reauthorization."));
    }

    private async Task<Result<DecideApprovalOutcomeDto>> ReconcileSuccessfulWriteInFreshScopeAsync(
        ApprovalId approvalId,
        WorkflowsSettings wfSettings,
        Principal approverPrincipal,
        DateTimeOffset? originalExecutionIntentRecordedAtUtc,
        IApprovalDispatchLease? existingLease,
        string executionResponseJson,
        DateTimeOffset occurredAtUtc)
    {
        if (scopeFactory is null)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.concurrent_claim_conflict",
                "Approval request was modified concurrently during execution finalization."));
        }

        IApprovalDispatchLease? acquiredFreshLease = null;
        if (dispatchLeaseProvider is not null)
        {
            var holdsExistingLease = existingLease is not null &&
                                     !existingLease.LeaseLostToken.IsCancellationRequested &&
                                     await existingLease.VerifyStillHeldAsync(CancellationToken.None);
            if (!holdsExistingLease)
            {
                if (existingLease is not null)
                    await existingLease.DisposeAsync();

                var leaseResult = await dispatchLeaseProvider.TryAcquireAsync(approvalId, CancellationToken.None);
                if (!leaseResult.IsAcquired)
                {
                    using var inspectScope = scopeFactory.CreateScope();
                    var inspectRepo = inspectScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
                    var observed = await inspectRepo.GetByIdAsync(approvalId, CancellationToken.None);
                    if (observed is { Status: ApprovalStatus.Executed })
                    {
                        return Result.Success(new DecideApprovalOutcomeDto(
                            ApprovalDtoMapper.ToDetailDto(observed, wfSettings.EnforceSeparationOfDuties),
                            ExecutionResponseJson: executionResponseJson));
                    }

                    return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                        "workflow.concurrent_claim_conflict",
                        "Approval request is currently held by another dispatch or recovery operation."));
                }

                acquiredFreshLease = leaseResult.Lease;
            }
        }

        await using var reconciliationLease = acquiredFreshLease;
        using var freshScope = scopeFactory.CreateScope();
        var freshApprovalRepo = freshScope.ServiceProvider.GetRequiredService<IApprovalRequestRepository>();
        var freshRunRepo = freshScope.ServiceProvider.GetRequiredService<IWorkflowRunRepository>();
        var freshUow = freshScope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var freshOutbox = freshScope.ServiceProvider.GetService<IIntegrationEventOutbox>();

        var committedApproval = await freshApprovalRepo.GetByIdAsync(approvalId, CancellationToken.None);
        if (committedApproval is null)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.approval_not_found",
                "Approval request was not found during execution reconciliation."));
        }

        if (committedApproval.Status == ApprovalStatus.Executed)
        {
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(committedApproval, wfSettings.EnforceSeparationOfDuties),
                ExecutionResponseJson: executionResponseJson));
        }

        var matchesOriginalAttempt =
            TimestampsMatchToMicrosecond(committedApproval.ExecutionIntentRecordedAtUtc, originalExecutionIntentRecordedAtUtc) &&
            committedApproval.ApproverPrincipal == approverPrincipal;

        if (!matchesOriginalAttempt)
        {
            if (committedApproval.Status == ApprovalStatus.AwaitingReauthorization)
            {
                return Result.Success(new DecideApprovalOutcomeDto(
                    ApprovalDtoMapper.ToDetailDto(committedApproval, wfSettings.EnforceSeparationOfDuties),
                    ReauthorizationRequired: true));
            }

            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.concurrent_claim_conflict",
                "Approval request was reclaimed by a newer dispatch attempt; refusing to overwrite newer state."));
        }

        if (committedApproval.Status is not (ApprovalStatus.AwaitingReauthorization or ApprovalStatus.DispatchPending))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.concurrent_claim_conflict",
                $"Approval request transitioned concurrently to '{committedApproval.Status}' during execution finalization."));
        }

        var committedRun = await freshRunRepo.GetByIdAsync(committedApproval.WorkflowRunId, CancellationToken.None);
        SerializedAgentState? finalState = null;
        if (committedRun is not null &&
            committedRun.Status is WorkflowStatus.WaitingForApproval or WorkflowStatus.Running)
        {
            finalState = await workflowRunner.ResumeAndCompleteAsync(
                committedRun,
                executionResponseJson,
                CancellationToken.None);
        }

        await freshUow.BeginAsync(CancellationToken.None);
        try
        {
            if (committedApproval.Status == ApprovalStatus.AwaitingReauthorization)
                committedApproval.ReconcileExecutedFromReauthorizationPause(approverPrincipal, occurredAtUtc);
            else
                committedApproval.MarkExecuted(approverPrincipal, occurredAtUtc);

            if (committedRun is not null &&
                committedRun.Status is WorkflowStatus.WaitingForApproval or WorkflowStatus.Running)
            {
                if (committedRun.Status == WorkflowStatus.WaitingForApproval)
                    committedRun.Resume(occurredAtUtc);

                committedRun.Complete(finalState, occurredAtUtc);
            }

            await freshApprovalRepo.UpdateAsync(committedApproval, CancellationToken.None);
            if (committedRun is not null)
                await freshRunRepo.UpdateAsync(committedRun, CancellationToken.None);

            await freshUow.SaveChangesAsync(CancellationToken.None);
            WorkflowEventPublisher.EnqueueAudit(freshOutbox, committedApproval, "Executed", occurredAtUtc, approverPrincipal.ToString());
            await freshUow.CommitAsync(CancellationToken.None);
        }
        catch
        {
            await freshUow.RollbackAsync(CancellationToken.None);
            throw;
        }

        await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, committedApproval, committedRun, CancellationToken.None);
        await WorkflowEventPublisher.PublishAuditAsync(publisher, committedApproval, "Executed", occurredAtUtc, CancellationToken.None);
        broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(committedApproval, occurredAtUtc));
        return Result.Success(new DecideApprovalOutcomeDto(
            ApprovalDtoMapper.ToDetailDto(committedApproval, wfSettings.EnforceSeparationOfDuties),
            ExecutionResponseJson: executionResponseJson));
    }

    private static bool TimestampsMatchToMicrosecond(DateTimeOffset? left, DateTimeOffset? right)
    {
        if (!left.HasValue || !right.HasValue)
            return !left.HasValue && !right.HasValue;

        return Math.Abs((left.Value.UtcDateTime - right.Value.UtcDateTime).Ticks) <= TimeSpan.TicksPerMicrosecond;
    }
}
