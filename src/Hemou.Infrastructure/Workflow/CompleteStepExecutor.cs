using Microsoft.Agents.AI.Workflows;

namespace Hemou.Infrastructure.Workflow;

internal sealed class CompleteStepExecutor() : Executor<string, string>("complete-step")
{
    public override ValueTask<string> HandleAsync(
        string message,
        IWorkflowContext context,
        CancellationToken cancellationToken = default)
    {
        return ValueTask.FromResult($"completed:{message}");
    }
}
