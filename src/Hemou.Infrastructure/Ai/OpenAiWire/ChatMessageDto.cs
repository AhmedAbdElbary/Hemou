using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Ai;

internal sealed record ChatMessageDto(
    string? Role,
    string? Content,
    [property: JsonPropertyName("tool_calls")] List<ToolCallDto>? ToolCalls);
