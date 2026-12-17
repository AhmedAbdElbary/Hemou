namespace Hemou.Infrastructure.Ai;

internal sealed record ChatStreamChunkDto(string? Model, List<ChatStreamChoiceDto>? Choices, UsageDto? Usage);
