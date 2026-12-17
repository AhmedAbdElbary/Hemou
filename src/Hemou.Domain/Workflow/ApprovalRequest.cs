using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed class ApprovalRequest : AggregateRoot<ApprovalId>
{
    private readonly List<Guid> _involvedDocumentIds = [];

    private ApprovalRequest()
        : base(default)
    {
    }

    private ApprovalRequest(
        ApprovalId id,
        WorkflowRunId workflowRunId,
        string toolName,
        string targetResource,
        ActionDiff diff,
        IEnumerable<Guid> involvedDocumentIds,
        Principal requesterPrincipal,
        IdempotencyKey idempotencyKey,
        string payloadHash,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset createdAtUtc)
        : base(id)
    {
        if (workflowRunId.Value == Guid.Empty)
            throw new ArgumentException("WorkflowRunId cannot be empty.", nameof(workflowRunId));
        if (string.IsNullOrWhiteSpace(toolName))
            throw new ArgumentException("ToolName cannot be empty.", nameof(toolName));
        if (string.IsNullOrWhiteSpace(targetResource))
            throw new ArgumentException("TargetResource cannot be empty.", nameof(targetResource));
        if (string.IsNullOrWhiteSpace(payloadHash) || payloadHash.Trim().Length != 64)
            throw new ArgumentException("PayloadHash must be a 64-character SHA-256 hex string.", nameof(payloadHash));
        if (expiresAtUtc <= createdAtUtc)
            throw new ArgumentException("ExpiresAtUtc must be after CreatedAtUtc.", nameof(expiresAtUtc));

        WorkflowRunId = workflowRunId;
        ToolName = toolName.Trim();
        TargetResource = targetResource.Trim();
        Diff = diff ?? throw new ArgumentNullException(nameof(diff));
        _involvedDocumentIds.AddRange(involvedDocumentIds.Where(d => d != Guid.Empty).Distinct());
        RequesterPrincipal = requesterPrincipal ?? throw new ArgumentNullException(nameof(requesterPrincipal));
        IdempotencyKey = idempotencyKey ?? throw new ArgumentNullException(nameof(idempotencyKey));
        PayloadHash = payloadHash.Trim();
        Status = ApprovalStatus.Pending;
        ExpiresAtUtc = expiresAtUtc;
        CreatedAtUtc = createdAtUtc;
        StatusUpdatedAtUtc = createdAtUtc;
        RowVersion = 1;
    }

    public WorkflowRunId WorkflowRunId { get; private set; }
    public string ToolName { get; private set; } = string.Empty;
    public string TargetResource { get; private set; } = string.Empty;
    public ActionDiff Diff { get; private set; } = null!;
    public string? EditedArgsJson { get; private set; }
    public IReadOnlyList<Guid> InvolvedDocumentIds => _involvedDocumentIds;
    public Principal RequesterPrincipal { get; private set; } = null!;
    public Principal? ApproverPrincipal { get; private set; }
    public Principal? ExecutorPrincipal { get; private set; }
    public ApprovalStatus Status { get; private set; }
    public IdempotencyKey IdempotencyKey { get; private set; } = null!;
    public string PayloadHash { get; private set; } = string.Empty;
    public DateTimeOffset? ExecutionIntentRecordedAtUtc { get; private set; }
    public DateTimeOffset? DispatchAttemptedAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? DecidedAtUtc { get; private set; }
    public DateTimeOffset? ExecutedAtUtc { get; private set; }
    public string? DecisionNote { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset StatusUpdatedAtUtc { get; private set; }
    public int RowVersion { get; private set; }

    public static ApprovalRequest Create(
        WorkflowRunId workflowRunId,
        string toolName,
        string targetResource,
        ActionDiff diff,
        IEnumerable<Guid>? involvedDocumentIds,
        Principal requesterPrincipal,
        IdempotencyKey idempotencyKey,
        string payloadHash,
        DateTimeOffset expiresAtUtc,
        DateTimeOffset createdAtUtc)
    {
        return new ApprovalRequest(
            ApprovalId.New(),
            workflowRunId,
            toolName,
            targetResource,
            diff,
            involvedDocumentIds ?? [],
            requesterPrincipal,
            idempotencyKey,
            payloadHash,
            expiresAtUtc,
            createdAtUtc);
    }

    public void ClaimForExecution(
        Principal approverPrincipal,
        string? currentTargetVersionETag,
        bool enforceSeparationOfDuties,
        string? decisionNote,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(approverPrincipal);

        if (Status != ApprovalStatus.Pending)
            throw new InvalidOperationException($"Approval request can only be claimed from Pending status, but is '{Status}'.");

        EnsureNotExpired(utcNow);
        EnsureSeparationOfDuties(approverPrincipal, enforceSeparationOfDuties);
        EnsureNoTargetDrift(currentTargetVersionETag);

        Status = ApprovalStatus.DispatchPending;
        ApproverPrincipal = approverPrincipal;
        DecidedAtUtc = utcNow;
        ExecutionIntentRecordedAtUtc = utcNow;
        DecisionNote = decisionNote;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalGranted(Id, WorkflowRunId, approverPrincipal, IdempotencyKey, utcNow));
    }

    public void RequireReconfirmation(
        ActionDiff regeneratedDiff,
        string newPayloadHash,
        string reason,
        string? editedArgsJson,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(regeneratedDiff);

        if (Status is not (ApprovalStatus.Pending or ApprovalStatus.ReconfirmationRequired or ApprovalStatus.DispatchPending))
            throw new InvalidOperationException($"Cannot require reconfirmation from status '{Status}'.");

        EnsureNotExpired(utcNow);

        if (string.IsNullOrWhiteSpace(newPayloadHash) || newPayloadHash.Trim().Length != 64)
            throw new ArgumentException("PayloadHash must be a 64-character SHA-256 hex string.", nameof(newPayloadHash));

        Diff = regeneratedDiff;
        PayloadHash = newPayloadHash.Trim();
        if (!string.IsNullOrWhiteSpace(editedArgsJson))
            EditedArgsJson = editedArgsJson;

        Status = ApprovalStatus.ReconfirmationRequired;
        DecisionNote = reason;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalReconfirmationRequired(
            Id,
            WorkflowRunId,
            reason,
            regeneratedDiff.TargetVersionETag,
            utcNow));
    }

    public void ConfirmReconfirmation(
        Principal approverPrincipal,
        string? currentTargetVersionETag,
        bool enforceSeparationOfDuties,
        string? decisionNote,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(approverPrincipal);

        if (Status != ApprovalStatus.ReconfirmationRequired)
            throw new InvalidOperationException($"Approval request must be in ReconfirmationRequired status to confirm, but is '{Status}'.");

        EnsureNotExpired(utcNow);
        EnsureSeparationOfDuties(approverPrincipal, enforceSeparationOfDuties);
        EnsureNoTargetDrift(currentTargetVersionETag);

        Status = ApprovalStatus.DispatchPending;
        ApproverPrincipal = approverPrincipal;
        DecidedAtUtc = utcNow;
        ExecutionIntentRecordedAtUtc = utcNow;
        DecisionNote = decisionNote;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalGranted(Id, WorkflowRunId, approverPrincipal, IdempotencyKey, utcNow));
    }

    public void PauseForReauthorization(string reason, DateTimeOffset utcNow)
    {
        if (Status != ApprovalStatus.DispatchPending)
            throw new InvalidOperationException($"Can only pause for reauthorization from DispatchPending status, but is '{Status}'.");

        Status = ApprovalStatus.AwaitingReauthorization;
        DecisionNote = reason;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalPausedForReauthorization(Id, WorkflowRunId, reason, utcNow));
    }

    public void MarkDispatchAttempted(DateTimeOffset utcNow)
    {
        if (Status != ApprovalStatus.DispatchPending)
            throw new InvalidOperationException($"Can only mark dispatch attempted from DispatchPending status, but is '{Status}'.");

        if (DispatchAttemptedAtUtc is null)
            EnsureNotExpired(utcNow);

        DispatchAttemptedAtUtc ??= utcNow;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;
    }

    public void ResumeFromReauthorization(
        Principal approverPrincipal,
        bool enforceSeparationOfDuties,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(approverPrincipal);

        if (Status != ApprovalStatus.AwaitingReauthorization)
            throw new InvalidOperationException($"Can only resume from AwaitingReauthorization status, but is '{Status}'.");

        if (DispatchAttemptedAtUtc is null)
            EnsureNotExpired(utcNow);

        EnsureSeparationOfDuties(approverPrincipal, enforceSeparationOfDuties);

        Status = ApprovalStatus.DispatchPending;
        ApproverPrincipal = approverPrincipal;
        ExecutionIntentRecordedAtUtc = utcNow;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;
    }

    public void MarkExecuted(Principal executorPrincipal, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(executorPrincipal);

        if (Status != ApprovalStatus.DispatchPending)
            throw new InvalidOperationException($"Approval request can only be marked Executed from DispatchPending status, but is '{Status}'.");

        Status = ApprovalStatus.Executed;
        ExecutorPrincipal = executorPrincipal;
        ExecutedAtUtc = utcNow;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new WriteToolExecuted(
            Id,
            WorkflowRunId,
            ToolName,
            TargetResource,
            executorPrincipal,
            IdempotencyKey,
            utcNow));
    }

    public void ReconcileExecutedFromReauthorizationPause(Principal executorPrincipal, DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(executorPrincipal);

        if (Status != ApprovalStatus.AwaitingReauthorization)
        {
            throw new InvalidOperationException(
                $"Approval request can only reconcile execution from AwaitingReauthorization status, but is '{Status}'.");
        }

        if (DispatchAttemptedAtUtc is null)
        {
            throw new InvalidOperationException(
                "Cannot reconcile execution for an approval request that has never been dispatched.");
        }

        Status = ApprovalStatus.Executed;
        ExecutorPrincipal = executorPrincipal;
        ExecutedAtUtc = utcNow;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new WriteToolExecuted(
            Id,
            WorkflowRunId,
            ToolName,
            TargetResource,
            executorPrincipal,
            IdempotencyKey,
            utcNow));
    }

    public void Reject(
        Principal approverPrincipal,
        bool enforceSeparationOfDuties,
        string? decisionNote,
        DateTimeOffset utcNow)
    {
        ArgumentNullException.ThrowIfNull(approverPrincipal);

        if (Status is not (ApprovalStatus.Pending or ApprovalStatus.ReconfirmationRequired))
            throw new InvalidOperationException($"Cannot reject approval request from status '{Status}'.");

        EnsureNotExpired(utcNow);
        EnsureSeparationOfDuties(approverPrincipal, enforceSeparationOfDuties);

        Status = ApprovalStatus.Rejected;
        ApproverPrincipal = approverPrincipal;
        DecidedAtUtc = utcNow;
        DecisionNote = decisionNote;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalRejected(Id, WorkflowRunId, approverPrincipal, decisionNote, utcNow));
    }

    public void MarkExpired(DateTimeOffset utcNow)
    {
        var canExpire = Status is ApprovalStatus.Pending or ApprovalStatus.ReconfirmationRequired ||
                        (Status is ApprovalStatus.AwaitingReauthorization or ApprovalStatus.DispatchPending &&
                         DispatchAttemptedAtUtc is null);
        if (!canExpire)
            throw new InvalidOperationException($"Cannot expire approval request from status '{Status}'.");

        if (utcNow < ExpiresAtUtc)
            throw new InvalidOperationException("Cannot mark approval request expired before ExpiresAtUtc.");

        Status = ApprovalStatus.Expired;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalExpired(Id, WorkflowRunId, utcNow));
    }

    public void MarkFailed(string reason, DateTimeOffset utcNow)
    {
        if (Status != ApprovalStatus.DispatchPending)
            throw new InvalidOperationException($"Can only mark Failed from DispatchPending status, but is '{Status}'.");

        Status = ApprovalStatus.Failed;
        DecisionNote = reason;
        StatusUpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new ApprovalExecutionFailed(Id, WorkflowRunId, reason, utcNow));
    }

    private void EnsureNotExpired(DateTimeOffset utcNow)
    {
        if (utcNow >= ExpiresAtUtc)
            throw new InvalidOperationException("Approval request has expired.");
    }

    private void EnsureSeparationOfDuties(Principal approverPrincipal, bool enforceSeparationOfDuties)
    {
        if (enforceSeparationOfDuties && approverPrincipal == RequesterPrincipal)
            throw new InvalidOperationException("Separation of duties violation: requester cannot approve or reject their own request.");
    }

    private void EnsureNoTargetDrift(string? currentTargetVersionETag)
    {
        if (Diff.TargetVersionETag is not null &&
            !string.Equals(Diff.TargetVersionETag, currentTargetVersionETag, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Target version drift detected (expected '{Diff.TargetVersionETag}', actual '{currentTargetVersionETag}'). Reconfirmation is required.");
        }
    }
}
