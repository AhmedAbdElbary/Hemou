using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Ai;

internal sealed record ChatDeltaDto(
    string? Content,
    [property: JsonPropertyName("tool_calls")] List<ToolCallDto>? ToolCalls);
