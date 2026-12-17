using Hemou.Domain.Workflow;

namespace Hemou.Application.Workflow;

public sealed record WorkflowCheckpointResult(
    SerializedAgentState CheckpointState,
    string StepSummaryJson);
