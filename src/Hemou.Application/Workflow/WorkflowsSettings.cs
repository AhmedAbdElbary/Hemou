namespace Hemou.Application.Workflow;

public sealed record WorkflowsSettings(
    int ApprovalExpiryMinutes,
    bool EnforceSeparationOfDuties,
    int MaxStepsPerRun,
    int MinRemainingTokenLifetimeSeconds,
    int ExpirySweepIntervalSeconds);
