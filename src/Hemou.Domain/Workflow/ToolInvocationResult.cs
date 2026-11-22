namespace Hemou.Domain.Workflow;

public sealed record ToolInvocationResult(
    string ToolName,
    string Content,
    string Status,
    bool IsUntrusted = true);
