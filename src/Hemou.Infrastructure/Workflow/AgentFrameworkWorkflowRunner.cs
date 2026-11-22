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

    public async Task<SerializedAgentState> ResumeAndCompleteAsync(
        WorkflowRun run,
        string executionResultJson,
        CancellationToken cancellationToken = default)
    {
        string? checkpointId = null;
        using (var doc = JsonDocument.Parse(run.SerializedAgentState.Json))
        {
            if (doc.RootElement.TryGetProperty("checkpointId", out var cpIdEl) &&
                cpIdEl.ValueKind == JsonValueKind.String)
            {
                checkpointId = cpIdEl.GetString();
            }
        }

        var store = new InMemoryJsonCheckpointStore();
        var checkpointManager = CheckpointManager.CreateJson(store, JsonOptions);
        var executor = new DraftStepExecutor();
        var workflow = new WorkflowBuilder(executor)
            .WithName($"hemou-complete-{run.Id.Value:N}")
            .WithOutputFrom(executor)
            .Build();

        var completionSummary = JsonSerializer.Serialize(new
        {
            workflowRunId = run.Id.Value,
            resumedFromCheckpointId = checkpointId,
            phase = "completed"
        }, JsonOptions);

        await using var completedRun = await InProcessExecution.RunAsync(
            workflow,
            completionSummary,
            checkpointManager,
            run.Id.Value.ToString("N"),
            cancellationToken);

        var completedStateJson = JsonSerializer.Serialize(new
        {
            workflowRunId = run.Id.Value,
            phase = "completed",
            resumedFromCheckpointId = checkpointId,
            completionCheckpointId = store.LatestCheckpointInfo?.CheckpointId,
            executedAtUtc = DateTimeOffset.UtcNow
        }, JsonOptions);

        return new SerializedAgentState(completedStateJson);
    }
}
