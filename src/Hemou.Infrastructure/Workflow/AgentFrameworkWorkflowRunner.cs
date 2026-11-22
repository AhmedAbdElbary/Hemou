using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Microsoft.Agents.AI.Workflows;

namespace Hemou.Infrastructure.Workflow;

public sealed class AgentFrameworkWorkflowRunner : IWorkflowRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<WorkflowCheckpointResult> RunDraftStepAndCheckpointAsync(
        WorkflowRunId workflowRunId,
        string toolName,
        string targetResource,
        string validatedArgsJson,
        CancellationToken cancellationToken = default)
    {
        var store = new InMemoryJsonCheckpointStore();
        var checkpointManager = CheckpointManager.CreateJson(store, JsonOptions);
        var executor = new DraftStepExecutor();
        var workflow = new WorkflowBuilder(executor)
            .WithName($"hemou-{toolName}")
            .WithOutputFrom(executor)
            .Build();

        var stepSummary = JsonSerializer.Serialize(new
        {
            toolName,
            targetResource,
            phase = "waiting_for_approval"
        }, JsonOptions);

        await using var run = await InProcessExecution.RunAsync(
            workflow,
            stepSummary,
            checkpointManager,
            workflowRunId.Value.ToString("N"),
            cancellationToken);

        var checkpointStateJson = JsonSerializer.Serialize(new
        {
            workflowRunId = workflowRunId.Value,
            toolName,
            targetResource,
            checkpointId = store.LatestCheckpointInfo?.CheckpointId,
            agentFrameworkCheckpoint = store.LatestCheckpoint
        }, JsonOptions);

        return new WorkflowCheckpointResult(
            new SerializedAgentState(checkpointStateJson),
            stepSummary);
    }

    public Task<SerializedAgentState> ResumeAndCompleteAsync(
        WorkflowRun run,
        string executionResultJson,
        CancellationToken cancellationToken = default)
    {
        var completedStateJson = JsonSerializer.Serialize(new
        {
            workflowRunId = run.Id.Value,
            phase = "completed",
            executedAtUtc = DateTimeOffset.UtcNow
        }, JsonOptions);

        return Task.FromResult(new SerializedAgentState(completedStateJson));
    }
}
