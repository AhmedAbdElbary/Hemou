using Hemou.Application.Common;
using Hemou.Application.Identity.Contracts;
using Hemou.Application.Workflow.Contracts;
using Hemou.Domain.Workflow;
using Hemou.SharedKernel;
using Mediator;
using Microsoft.Extensions.DependencyInjection;

namespace Hemou.Application.Workflow;

public sealed class DecideApprovalHandler(
    IApprovalRequestRepository approvalRequestRepository,
    IWorkflowRunRepository workflowRunRepository,
    IToolRegistry toolRegistry,
    IToolArgumentValidator argumentValidator,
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
    : ICommandHandler<DecideApprovalCommand, Result<DecideApprovalOutcomeDto>>
{
    private TimeProvider Clock => timeProvider ?? TimeProvider.System;
    public async ValueTask<Result<DecideApprovalOutcomeDto>> Handle(
        DecideApprovalCommand command,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(command.Action))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.invalid_action",
                "A valid approval decision action is required."));
        }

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
                "Approver role is required to decide approval requests."));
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

        if (!HasAllRequiredScopes(userToken, definition.RequiredScopes))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.forbidden",
                $"Caller lacks required tool scope(s): {string.Join(", ", definition.RequiredScopes)}."));
        }

        var callerPrincipals = user.Principals;
        var hasDocAccess = await documentAclChecker.HasAccessToAllAsync(
            approval.InvolvedDocumentIds,
            callerPrincipals,
            cancellationToken);
        if (!hasDocAccess)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.forbidden",
                "Caller lacks ACL access to one or more involved documents."));
        }

        var approverPrincipal = new Principal(PrincipalKind.User, user.Subject);
        var wfSettings = workflowsSettingsProvider.GetSettings();
        var now = Clock.GetUtcNow();

        if (wfSettings.EnforceSeparationOfDuties && approverPrincipal == approval.RequesterPrincipal)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.separation_of_duties_violation",
                "Requester cannot approve or reject their own approval request."));
        }

        if (command.ExpectedRowVersion != approval.RowVersion ||
            !string.Equals(command.ExpectedPayloadHash, approval.PayloadHash, StringComparison.Ordinal))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.stale_confirmation",
                "Approval request was modified since it was reviewed. Refresh and confirm the updated diff."));
        }

        if (now >= approval.ExpiresAtUtc)
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.approval_expired",
                "Approval request has expired."));
        }

        if (command.Action == ApprovalDecisionAction.Reject)
        {
            try
            {
                approval.Reject(approverPrincipal, wfSettings.EnforceSeparationOfDuties, command.DecisionNote, now);
            }
            catch (InvalidOperationException ex)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError("workflow.invalid_state", ex.Message));
            }

            var runToCancel = await workflowRunRepository.GetByIdAsync(approval.WorkflowRunId, cancellationToken);
            if (runToCancel is not null &&
                runToCancel.Status is WorkflowStatus.Running or WorkflowStatus.WaitingForApproval)
            {
                runToCancel.Cancel(now);
            }

            try
            {
                await PersistStateAndEnqueueAuditAsync(approval, runToCancel, "Rejected", now, cancellationToken);
            }
            catch (ConcurrencyConflictException)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.concurrent_claim_conflict",
                    "Approval request was modified concurrently."));
            }

            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, runToCancel, cancellationToken);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Rejected", now, cancellationToken);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Success(new DecideApprovalOutcomeDto(ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties)));
        }

        var remainingLifetime = tokenLifetimeInspector.GetRemainingLifetime(userToken);
        if (remainingLifetime.HasValue &&
            remainingLifetime.Value < TimeSpan.FromSeconds(wfSettings.MinRemainingTokenLifetimeSeconds))
        {
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.reauthorization_required",
                "Approver token remaining lifetime is below the minimum threshold. Reauthorize and retry."));
        }

        var toolsSettings = toolsSettingsProvider.GetSettings();
        var resolvedTokenResult = await tokenExchangeStrategy.ResolveTokenAsync(
            userToken,
            toolsSettings.TargetAudience,
            cancellationToken);
        if (resolvedTokenResult.IsFailure)
            return Result.Failure<DecideApprovalOutcomeDto>(resolvedTokenResult.Error);

        var resolvedToken = resolvedTokenResult.Value;

        if (command.Action == ApprovalDecisionAction.EditAndApprove)
        {
            if (string.IsNullOrWhiteSpace(command.EditedArgsJson))
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.invalid_edited_args",
                    "EditedArgsJson is required for EditAndApprove."));
            }

            var validation = argumentValidator.Validate(definition.ParametersSchemaJson, command.EditedArgsJson);
            if (validation.IsFailure)
                return Result.Failure<DecideApprovalOutcomeDto>(validation.Error);

            var editedTarget = WorkflowTargetExtractor.ExtractTargetResource(command.EditedArgsJson);
            if (!string.Equals(editedTarget, approval.TargetResource, StringComparison.OrdinalIgnoreCase))
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.target_change_forbidden",
                    $"Edited arguments cannot retarget from '{approval.TargetResource}' to '{editedTarget}'."));
            }

            var editedDiffResult = await writeToolExecutor.BuildDiffAsync(
                approval.ToolName,
                command.EditedArgsJson,
                resolvedToken,
                cancellationToken);
            if (editedDiffResult.IsFailure)
                return Result.Failure<DecideApprovalOutcomeDto>(editedDiffResult.Error);

            var newHash = PayloadHasher.ComputeSha256Hex(
                approval.ToolName,
                approval.TargetResource,
                editedDiffResult.Value.FinalValidatedArgsJson);

            try
            {
                approval.RequireReconfirmation(
                    editedDiffResult.Value,
                    newHash,
                    command.DecisionNote ?? "Arguments edited by approver; reconfirmation required.",
                    command.EditedArgsJson,
                    now);
            }
            catch (InvalidOperationException ex)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError("workflow.invalid_state", ex.Message));
            }

            try
            {
                await PersistStateAndEnqueueAuditAsync(approval, null, "ReconfirmationRequired", now, cancellationToken, approverPrincipal.ToString());
            }
            catch (ConcurrencyConflictException)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.concurrent_claim_conflict",
                    "Approval request was modified concurrently."));
            }

            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, cancellationToken);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "ReconfirmationRequired", now, cancellationToken);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ReconfirmationRequired: true));
        }

        var currentDiffResult = await writeToolExecutor.BuildDiffAsync(
            approval.ToolName,
            approval.Diff.FinalValidatedArgsJson,
            resolvedToken,
            cancellationToken);
        if (currentDiffResult.IsFailure)
            return Result.Failure<DecideApprovalOutcomeDto>(currentDiffResult.Error);

        var currentDiff = currentDiffResult.Value;
        if (approval.Diff.TargetVersionETag is not null &&
            !string.Equals(approval.Diff.TargetVersionETag, currentDiff.TargetVersionETag, StringComparison.Ordinal))
        {
            var driftHash = PayloadHasher.ComputeSha256Hex(
                approval.ToolName,
                approval.TargetResource,
                currentDiff.FinalValidatedArgsJson);

            approval.RequireReconfirmation(
                currentDiff,
                driftHash,
                $"Target version drifted from {approval.Diff.TargetVersionETag} to {currentDiff.TargetVersionETag}.",
                null,
                now);

            try
            {
                await PersistStateAndEnqueueAuditAsync(approval, null, "ReconfirmationRequired", now, cancellationToken, approverPrincipal.ToString());
            }
            catch (ConcurrencyConflictException)
            {
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                    "workflow.concurrent_claim_conflict",
                    "Approval request was modified concurrently."));
            }

            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, cancellationToken);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "ReconfirmationRequired", now, cancellationToken);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ReconfirmationRequired: true));
        }

        var claimNow = Clock.GetUtcNow();
        var expectedRowVersion = approval.RowVersion;
        try
        {
            if (command.Action == ApprovalDecisionAction.Confirm)
                approval.ConfirmReconfirmation(approverPrincipal, currentDiff.TargetVersionETag, wfSettings.EnforceSeparationOfDuties, command.DecisionNote, claimNow);
            else
                approval.ClaimForExecution(approverPrincipal, currentDiff.TargetVersionETag, wfSettings.EnforceSeparationOfDuties, command.DecisionNote, claimNow);
        }
        catch (InvalidOperationException ex)
        {
            if (claimNow >= approval.ExpiresAtUtc && approval.DispatchAttemptedAtUtc is null &&
                approval.Status is ApprovalStatus.Pending or ApprovalStatus.ReconfirmationRequired)
            {
                approval.MarkExpired(claimNow);
                await PersistStateAndEnqueueAuditAsync(approval, null, "Expired", claimNow, CancellationToken.None, approverPrincipal.ToString());
                await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
                await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Expired", claimNow, CancellationToken.None);
                broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, claimNow));
                return Result.Failure<DecideApprovalOutcomeDto>(new DomainError("workflow.approval_expired", "Approval request has expired."));
            }

            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError("workflow.invalid_state", ex.Message));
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
                "Approval request was already claimed or modified concurrently."));
        }

        broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, claimNow));

        return await DispatchAndFinalizeAsync(
            approval,
            definition,
            wfSettings,
            approverPrincipal,
            resolvedToken,
            ownedLease,
            cancellationToken);
    }

    private async Task<Result<DecideApprovalOutcomeDto>> DispatchAndFinalizeAsync(
        ApprovalRequest approval,
        ToolDefinition definition,
        WorkflowsSettings wfSettings,
        Principal executorPrincipal,
        string resolvedToken,
        IApprovalDispatchLease? dispatchLease,
        CancellationToken cancellationToken)
    {
        var now = Clock.GetUtcNow();

        if (approval.DispatchAttemptedAtUtc is null && now >= approval.ExpiresAtUtc)
        {
            approval.MarkExpired(now);
            await PersistStateAndEnqueueAuditAsync(approval, null, "Expired", now, CancellationToken.None, executorPrincipal.ToString());
            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Expired", now, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Failure<DecideApprovalOutcomeDto>(new DomainError(
                "workflow.approval_expired",
                "Approval request expired before first dispatch."));
        }

        var resolvedLifetime = tokenLifetimeInspector.GetRemainingLifetime(resolvedToken);
        if (!HasAllRequiredScopes(resolvedToken, definition.RequiredScopes) ||
            !resolvedLifetime.HasValue ||
            resolvedLifetime.Value < TimeSpan.FromSeconds(wfSettings.MinRemainingTokenLifetimeSeconds))
        {
            approval.PauseForReauthorization(
                "Resolved dispatch token lacks required scopes, exp claim, or minimum remaining lifetime.",
                now);
            await PersistStateAndEnqueueAuditAsync(approval, null, "AwaitingReauthorization", now, CancellationToken.None, executorPrincipal.ToString());
            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "AwaitingReauthorization", now, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ReauthorizationRequired: true));
        }

        if (dispatchLease is not null &&
            (dispatchLease.LeaseLostToken.IsCancellationRequested ||
             !await dispatchLease.VerifyStillHeldAsync(CancellationToken.None)))
        {
            return await PauseForReauthorizationHandlingRaceAsync(
                approval,
                wfSettings,
                executorPrincipal,
                "Approval dispatch lease was lost before upstream execution; reauthorization required.",
                now);
        }

        approval.MarkDispatchAttempted(now);
        try
        {
            await approvalRequestRepository.UpdateAsync(approval, CancellationToken.None);
        }
        catch (ConcurrencyConflictException) when (dispatchLease is { LeaseLostToken.IsCancellationRequested: true })
        {
            return await ReturnExistingPausedApprovalAsync(approval, wfSettings);
        }

        Result<WriteToolExecutionResult> execResult;
        // ADR-0009: post-claim dispatch stays independent of client disconnects; only lease loss cancels in-flight dispatch.
        var dispatchToken = dispatchLease?.LeaseLostToken ?? CancellationToken.None;
        try
        {
            execResult = await writeToolExecutor.ExecuteApprovedAsync(approval, resolvedToken, dispatchToken);
        }
        catch (OperationCanceledException)
        {
            var reason = dispatchLease is { LeaseLostToken.IsCancellationRequested: true }
                ? "Approval dispatch lease was lost during execution; dispatch was cancelled and reauthorization is required."
                : "Write tool dispatch was cancelled or timed out; reauthorization required.";
            execResult = Result.Failure<WriteToolExecutionResult>(new DomainError("workflow.timeout", reason));
        }

        now = DateTimeOffset.UtcNow;
        var originalExecutionIntentRecordedAtUtc = approval.ExecutionIntentRecordedAtUtc;
        if (execResult.IsSuccess)
        {
            var run = await workflowRunRepository.GetByIdAsync(approval.WorkflowRunId, CancellationToken.None);
            if (run is not null && run.Status is not (WorkflowStatus.WaitingForApproval or WorkflowStatus.Running))
            {
                return await ReconcileSuccessfulWriteInFreshScopeAsync(
                    approval.Id,
                    wfSettings,
                    executorPrincipal,
                    originalExecutionIntentRecordedAtUtc,
                    dispatchLease,
                    execResult.Value.ResponseJson,
                    now);
            }

            SerializedAgentState? finalState = null;
            if (run is not null)
                finalState = await workflowRunner.ResumeAndCompleteAsync(run, execResult.Value.ResponseJson, CancellationToken.None);

            await unitOfWork.BeginAsync(CancellationToken.None);
            try
            {
                approval.MarkExecuted(executorPrincipal, now);
                if (run is not null)
                {
                    if (run.Status == WorkflowStatus.WaitingForApproval)
                        run.Resume(now);

                    run.Complete(finalState, now);
                }

                await approvalRequestRepository.UpdateAsync(approval, CancellationToken.None);
                if (run is not null)
                    await workflowRunRepository.UpdateAsync(run, CancellationToken.None);

                await unitOfWork.SaveChangesAsync(CancellationToken.None);
                WorkflowEventPublisher.EnqueueAudit(outbox, approval, "Executed", now, executorPrincipal.ToString());
                await unitOfWork.CommitAsync(CancellationToken.None);
            }
            catch (ConcurrencyConflictException)
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                return await ReconcileSuccessfulWriteInFreshScopeAsync(
                    approval.Id,
                    wfSettings,
                    executorPrincipal,
                    originalExecutionIntentRecordedAtUtc,
                    dispatchLease,
                    execResult.Value.ResponseJson,
                    now);
            }
            catch
            {
                await unitOfWork.RollbackAsync(CancellationToken.None);
                throw;
            }

            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, run, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Executed", now, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ExecutionResponseJson: execResult.Value.ResponseJson));
        }

        var errorCode = execResult.Error.Code;

        if (errorCode == "workflow.upstream_precondition_failed")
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
                    now);
                await PersistStateAndEnqueueAuditAsync(approval, null, "ReconfirmationRequired", now, CancellationToken.None, executorPrincipal.ToString());
                await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
                await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "ReconfirmationRequired", now, CancellationToken.None);
                broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
                return Result.Success(new DecideApprovalOutcomeDto(
                    ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                    ReconfirmationRequired: true));
            }

            approval.PauseForReauthorization(
                $"Precondition failed (412) and diff refresh failed ({freshDiffResult.Error.Message}); reauthorization required.",
                now);
            await PersistStateAndEnqueueAuditAsync(approval, null, "AwaitingReauthorization", now, CancellationToken.None, executorPrincipal.ToString());
            await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, null, CancellationToken.None);
            await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "AwaitingReauthorization", now, CancellationToken.None);
            broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
            return Result.Success(new DecideApprovalOutcomeDto(
                ApprovalDtoMapper.ToDetailDto(approval, wfSettings.EnforceSeparationOfDuties),
                ReauthorizationRequired: true));
        }

        if (errorCode is "workflow.upstream_unauthorized" or "workflow.upstream_error" or "workflow.timeout")
        {
            return await PauseForReauthorizationHandlingRaceAsync(
                approval,
                wfSettings,
                executorPrincipal,
                execResult.Error.Message,
                now);
        }

        var failedRun = await workflowRunRepository.GetByIdAsync(approval.WorkflowRunId, CancellationToken.None);
        await unitOfWork.BeginAsync(CancellationToken.None);
        try
        {
            approval.MarkFailed(execResult.Error.Message, now);
            if (failedRun is not null && failedRun.Status is WorkflowStatus.Running or WorkflowStatus.WaitingForApproval)
                failedRun.Fail(now);

            await unitOfWork.SaveChangesAsync(CancellationToken.None);
            WorkflowEventPublisher.EnqueueAudit(outbox, approval, "Failed", now, executorPrincipal.ToString());
            await unitOfWork.CommitAsync(CancellationToken.None);
        }
        catch
        {
            await unitOfWork.RollbackAsync(CancellationToken.None);
            throw;
        }

        await WorkflowEventPublisher.PublishPendingEventsAsync(publisher, approval, failedRun, CancellationToken.None);
        await WorkflowEventPublisher.PublishAuditAsync(publisher, approval, "Failed", now, CancellationToken.None);
        broadcaster.Publish(ApprovalDtoMapper.ToStatusChangedEvent(approval, now));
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
        Principal executorPrincipal,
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
                executorPrincipal.ToString());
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
        Principal executorPrincipal,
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
            committedApproval.ApproverPrincipal == executorPrincipal;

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
                committedApproval.ReconcileExecutedFromReauthorizationPause(executorPrincipal, occurredAtUtc);
            else
                committedApproval.MarkExecuted(executorPrincipal, occurredAtUtc);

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
            WorkflowEventPublisher.EnqueueAudit(freshOutbox, committedApproval, "Executed", occurredAtUtc, executorPrincipal.ToString());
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

    private static bool HasAllRequiredScopes(string bearerToken, IReadOnlyList<string> requiredScopes)
    {
        if (requiredScopes.Count == 0)
            return true;

        var tokenScopes = JwtScopeReader.ExtractScopes(bearerToken);
        return requiredScopes.All(s => tokenScopes.Contains(s));
    }
}
