using System.ComponentModel.DataAnnotations;

namespace Hemou.Infrastructure.Workflow;

public sealed class WorkflowsOptions
{
    public const string SectionName = "Hemou:Workflows";

    [Range(1, 10080)]
    public int ApprovalExpiryMinutes { get; init; } = 60;

    public bool EnforceSeparationOfDuties { get; init; } = true;

    [Range(1, 100)]
    public int MaxStepsPerRun { get; init; } = 10;

    [Range(0, 3600)]
    public int MinRemainingTokenLifetimeSeconds { get; init; } = 60;

    [Range(5, 3600)]
    public int ExpirySweepIntervalSeconds { get; init; } = 60;

    [Range(1, 86400)]
    public int StaleDispatchTimeoutSeconds { get; init; } = 120;

    [Range(1, 256)]
    public int MaxConcurrentDispatchLeases { get; init; } = 16;

    [Range(0, 60)]
    public int DispatchLeaseAcquireTimeoutSeconds { get; init; } = 2;

    [Range(1, 60)]
    public int DispatchLeaseHeartbeatIntervalSeconds { get; init; } = 5;
}
