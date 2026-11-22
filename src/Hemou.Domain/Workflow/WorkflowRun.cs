using Hemou.SharedKernel;

namespace Hemou.Domain.Workflow;

public sealed class WorkflowRun : AggregateRoot<WorkflowRunId>
{
    private readonly List<WorkflowStep> _steps = [];
    private readonly List<Guid> _involvedDocumentIds = [];

    private WorkflowRun()
        : base(default)
    {
    }

    private WorkflowRun(
        WorkflowRunId id,
        Guid conversationId,
        Principal requesterPrincipal,
        IEnumerable<Guid> involvedDocumentIds,
        SerializedAgentState serializedAgentState,
        DateTimeOffset createdAtUtc)
        : base(id)
    {
        if (conversationId == Guid.Empty)
            throw new ArgumentException("ConversationId cannot be empty.", nameof(conversationId));

        ConversationId = conversationId;
        RequesterPrincipal = requesterPrincipal ?? throw new ArgumentNullException(nameof(requesterPrincipal));
        _involvedDocumentIds.AddRange(involvedDocumentIds.Where(d => d != Guid.Empty).Distinct());
        Status = WorkflowStatus.Running;
        SerializedAgentState = serializedAgentState ?? throw new ArgumentNullException(nameof(serializedAgentState));
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
        RowVersion = 1;
    }

    public Guid ConversationId { get; private set; }
    public Principal RequesterPrincipal { get; private set; } = null!;
    public IReadOnlyList<Guid> InvolvedDocumentIds => _involvedDocumentIds;
    public WorkflowStatus Status { get; private set; }
    public SerializedAgentState SerializedAgentState { get; private set; } = SerializedAgentState.Empty;
    public IReadOnlyList<WorkflowStep> Steps => _steps;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }
    public int RowVersion { get; private set; }

    public static WorkflowRun Start(
        Guid conversationId,
        Principal requesterPrincipal,
        IEnumerable<Guid>? involvedDocumentIds,
        DateTimeOffset utcNow)
    {
        return new WorkflowRun(
            WorkflowRunId.New(),
            conversationId,
            requesterPrincipal,
            involvedDocumentIds ?? [],
            SerializedAgentState.Empty,
            utcNow);
    }

    public WorkflowStep AddStep(string stepName, string summaryJson, int maxStepsPerRun, DateTimeOffset utcNow)
    {
        EnsureNotTerminal();
        if (Status != WorkflowStatus.Running)
            throw new InvalidOperationException($"Cannot add step while workflow is in status '{Status}'.");

        if (maxStepsPerRun <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxStepsPerRun));

        if (_steps.Count >= maxStepsPerRun)
            throw new InvalidOperationException($"Workflow run exceeded maximum step count ({maxStepsPerRun}).");

        var step = new WorkflowStep(Guid.NewGuid(), _steps.Count, stepName, WorkflowStepStatus.Running, summaryJson, utcNow);
        _steps.Add(step);
        UpdatedAtUtc = utcNow;
        RowVersion++;
        return step;
    }

    public void CompleteStep(int ordinal, WorkflowStepStatus status, string? summaryJson, DateTimeOffset utcNow)
    {
        var step = _steps.FirstOrDefault(s => s.Ordinal == ordinal)
            ?? throw new InvalidOperationException($"Workflow step {ordinal} was not found.");

        step.UpdateStatus(status, summaryJson);
        UpdatedAtUtc = utcNow;
        RowVersion++;
    }

    public void PauseForApproval(
        ApprovalId approvalId,
        string toolName,
        string targetResource,
        SerializedAgentState checkpointState,
        DateTimeOffset utcNow)
    {
        if (Status != WorkflowStatus.Running)
            throw new InvalidOperationException($"Cannot pause workflow from status '{Status}'.");

        SerializedAgentState = checkpointState ?? throw new ArgumentNullException(nameof(checkpointState));
        Status = WorkflowStatus.WaitingForApproval;
        UpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new WorkflowPausedForApproval(Id, approvalId, toolName, targetResource, utcNow));
    }

    public void Resume(DateTimeOffset utcNow)
    {
        if (Status != WorkflowStatus.WaitingForApproval)
            throw new InvalidOperationException($"Cannot resume workflow from status '{Status}'.");

        Status = WorkflowStatus.Running;
        UpdatedAtUtc = utcNow;
        RowVersion++;

        RaiseDomainEvent(new WorkflowResumed(Id, utcNow));
    }

    public void Complete(SerializedAgentState? finalState, DateTimeOffset utcNow)
    {
        EnsureNotTerminal();
        if (finalState is not null)
            SerializedAgentState = finalState;

        Status = WorkflowStatus.Completed;
        UpdatedAtUtc = utcNow;
        RowVersion++;
    }

    public void Fail(DateTimeOffset utcNow)
    {
        EnsureNotTerminal();
        Status = WorkflowStatus.Failed;
        UpdatedAtUtc = utcNow;
        RowVersion++;
    }

    public void Cancel(DateTimeOffset utcNow)
    {
        EnsureNotTerminal();
        Status = WorkflowStatus.Cancelled;
        UpdatedAtUtc = utcNow;
        RowVersion++;
    }

    private void EnsureNotTerminal()
    {
        if (Status is WorkflowStatus.Completed or WorkflowStatus.Failed or WorkflowStatus.Cancelled)
            throw new InvalidOperationException($"Workflow run is already in terminal status '{Status}'.");
    }
}
