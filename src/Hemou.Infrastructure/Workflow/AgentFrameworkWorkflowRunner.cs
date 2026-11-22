using System.Text.Json;
using Hemou.Application.Workflow;
using Hemou.Domain.Workflow;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;

namespace Hemou.Infrastructure.Workflow;

public sealed class AgentFrameworkWorkflowRunner : IWorkflowRunner
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        AllowOutOfOrderMetadataProperties = true
    };

    public async Task<WorkflowCheckpointResult> RunDraftStepAndCheckpointAsync(
        WorkflowRunId workflowRunId,
        string toolName,
        string targetResource,
        string validatedArgsJson,
        CancellationToken cancellationToken = default)
    {
        var store = new InMemoryJsonCheckpointStore();
        var checkpointManager = CheckpointManager.CreateJson(store, JsonOptions);
        var (workflow, _) = BuildApprovalWorkflow($"hemou-{toolName}");

        var stepSummary = JsonSerializer.Serialize(new
        {
            toolName,
            targetResource,
            phase = "waiting_for_approval"
        }, JsonOptions);

        var runKey = workflowRunId.Value.ToString("N");
        string? pendingRequestId = null;

        await using var run = await InProcessExecution.RunStreamingAsync(
            workflow,
            stepSummary,
            checkpointManager,
            runKey,
            cancellationToken);

        await foreach (var evt in run.WatchStreamAsync(cancellationToken))
        {
            if (evt is RequestInfoEvent reqEvt)
            {
                pendingRequestId = reqEvt.Request.RequestId;
            }
            else if (evt is SuperStepCompletedEvent && pendingRequestId is not null)
            {
                break;
            }
        }

        var checkpointStateJson = JsonSerializer.Serialize(new
        {
            workflowRunId = workflowRunId.Value,
            toolName,
            targetResource,
            checkpointId = store.LatestCheckpointInfo?.CheckpointId,
            pendingRequestId,
            checkpointsJson = JsonSerializer.Serialize(store.ExportCheckpoints(), JsonOptions),
            indexJson = JsonSerializer.Serialize(store.ExportIndex(), JsonOptions)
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
        using var doc = JsonDocument.Parse(run.SerializedAgentState.Json);
        var root = doc.RootElement;

        var checkpointId = root.GetProperty("checkpointId").GetString()!;
        var pendingRequestId = root.GetProperty("pendingRequestId").GetString()!;
        var checkpoints = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
            root.GetProperty("checkpointsJson").GetString()!, JsonOptions) ?? [];
        var index = JsonSerializer.Deserialize<Dictionary<string, List<CheckpointInfo>>>(
            root.GetProperty("indexJson").GetString()!, JsonOptions) ?? [];

        var runKey = run.Id.Value.ToString("N");
        var store = new InMemoryJsonCheckpointStore();
        store.ImportState(checkpoints, index);

        var checkpointManager = CheckpointManager.CreateJson(store, JsonOptions);
        var (workflow, approvalPort) = BuildApprovalWorkflow($"hemou-resume-{runKey}");
        var checkpointInfo = new CheckpointInfo(runKey, checkpointId);

        await using var resumed = await InProcessExecution.ResumeStreamingAsync(
            workflow,
            checkpointInfo,
            checkpointManager,
            cancellationToken);

        var portInfo = new RequestPortInfo(
            new TypeId(typeof(string)),
            new TypeId(typeof(string)),
            approvalPort.Id);
        var response = new ExternalResponse(
            portInfo,
            pendingRequestId,
            new PortableValue(executionResultJson));

        await resumed.SendResponseAsync(response);

        string? completionOutput = null;
        var seenEvents = new List<string>();
        await foreach (var evt in resumed.WatchStreamAsync(cancellationToken))
        {
            seenEvents.Add(evt.GetType().Name);
            if (evt is WorkflowOutputEvent outputEvt)
            {
                completionOutput = outputEvt.Data?.ToString();
                break;
            }
            if (evt is WorkflowErrorEvent errEvt)
                throw new InvalidOperationException($"AF workflow failed on resume: {errEvt.Exception}");
        }

        if (completionOutput is null)
            throw new InvalidOperationException($"AF workflow resumed without output. Events: {string.Join(", ", seenEvents)}");

        var completedStateJson = JsonSerializer.Serialize(new
        {
            workflowRunId = run.Id.Value,
            phase = "completed",
            resumedCheckpointId = checkpointId,
            completionCheckpointId = store.LatestCheckpointInfo?.CheckpointId,
            completionOutput,
            executedAtUtc = DateTimeOffset.UtcNow
        }, JsonOptions);

        return new SerializedAgentState(completedStateJson);
    }

    private static (Microsoft.Agents.AI.Workflows.Workflow Workflow, RequestPort ApprovalPort) BuildApprovalWorkflow(string name)
    {
        var draft = new DraftStepExecutor();
        var approvalPort = RequestPort.Create<string, string>("approval");
        var complete = new CompleteStepExecutor();

        var workflow = new WorkflowBuilder(draft)
            .WithName(name)
            .AddEdge(draft, approvalPort)
            .AddEdge(approvalPort, complete)
            .WithOutputFrom(complete)
            .Build();

        return (workflow, approvalPort);
    }
}
