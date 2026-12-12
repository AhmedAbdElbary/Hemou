using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Ai;

internal sealed record ChatStreamChoiceDto(
    ChatDeltaDto? Delta,
    [property: JsonPropertyName("finish_reason")] string? FinishReason);
