using Microsoft.Agents.AI.Workflows;

namespace Hemou.Infrastructure.Workflow;

internal sealed class CompleteStepExecutor() : Executor<string, string>("complete-step")
{
    public override async ValueTask<string> HandleAsync(
        string message,
        IWorkflowContext context,
        CancellationToken cancellationToken = default)
    {
        var output = $"completed:{message}";
        await context.YieldOutputAsync(output, cancellationToken);
        return output;
    }
}
