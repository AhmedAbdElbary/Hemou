namespace Hemou.Application.Conversation;

public sealed record ToolCallEventDto(
    string ToolName,
    string Summary,
    string Status);
