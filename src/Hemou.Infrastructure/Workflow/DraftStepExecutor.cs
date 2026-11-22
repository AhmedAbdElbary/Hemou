using Microsoft.Agents.AI.Workflows;

namespace Hemou.Infrastructure.Workflow;

internal sealed class DraftStepExecutor() : Executor<string, string>("draft-step")
{
    public override ValueTask<string> HandleAsync(
        string message,
        IWorkflowContext context,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult(message);
    }
}
