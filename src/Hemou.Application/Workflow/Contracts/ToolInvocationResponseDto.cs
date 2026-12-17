namespace Hemou.Application.Workflow.Contracts;

public sealed record ToolInvocationResponseDto(
    string ToolName,
    string Content,
    string Status,
    bool IsUntrusted,
    long DurationMs);
