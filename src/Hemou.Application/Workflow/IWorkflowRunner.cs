using Hemou.Domain.Workflow;

namespace Hemou.Application.Workflow;

public interface IWorkflowRunner
{
    Task<WorkflowCheckpointResult> RunDraftStepAndCheckpointAsync(
        WorkflowRunId workflowRunId,
        string toolName,
        string targetResource,
        string validatedArgsJson,
        CancellationToken cancellationToken = default);

    Task<SerializedAgentState> ResumeAndCompleteAsync(
        WorkflowRun run,
        string executionResultJson,
        CancellationToken cancellationToken = default);
}
