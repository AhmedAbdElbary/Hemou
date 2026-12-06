using System.Text.Json.Serialization;

namespace Hemou.Infrastructure.Ai;

internal sealed record ChatChoiceDto(
    ChatMessageDto? Message,
    [property: JsonPropertyName("finish_reason")] string? FinishReason);
