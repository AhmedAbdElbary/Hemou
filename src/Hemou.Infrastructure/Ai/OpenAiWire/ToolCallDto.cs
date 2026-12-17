using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Ai;

internal sealed record ToolCallDto(
    string? Id,
    string? Type,
    FunctionCallDto? Function,
    [property: JsonPropertyName("index")] int? Index = null);
